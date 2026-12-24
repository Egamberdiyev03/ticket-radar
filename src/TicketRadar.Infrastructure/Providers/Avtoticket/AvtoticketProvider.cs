using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

/// <summary>Bus tickets from avtoticket.uz, through the endpoint its own web page uses.</summary>
public sealed class AvtoticketProvider(HttpClient http, IOptions<AvtoticketOptions> options, TimeProvider timeProvider)
    : ITicketProvider
{
    private static readonly Uri TripsUrl = new("https://wapi.avtoticket.uz/api/api-trips");
    private static readonly TimeSpan DefaultPause = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan TashkentOffset = TimeSpan.FromHours(5);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly ConcurrentDictionary<TicketQuery, (DateTimeOffset ExpiresAt, IReadOnlyList<TicketOffer> Offers)> _cache = [];
    private readonly SemaphoreSlim _gate = new(1);
    private DateTimeOffset _nextRequestAt;
    private DateTimeOffset _pausedUntil;

    public string Name => "avtoticket";
    public TransportType Transport => TransportType.Bus;

    public bool Serves(string cityCode) => BusStops.All.Any(s => s.Code == cityCode);

    public async Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        if (FromCache(query) is { } cached)
        {
            return cached;
        }

        await WaitForTurnAsync(cancellationToken);
        if (FromCache(query) is { } justLoaded)
        {
            return justLoaded;
        }

        var offers = await LoadAsync(query, cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var expired in _cache.Where(e => e.Value.ExpiresAt <= now))
        {
            _cache.TryRemove(expired);
        }

        _cache[query] = (now + options.Value.CacheDuration, offers);
        return offers;
    }

    private IReadOnlyList<TicketOffer>? FromCache(TicketQuery query) =>
        _cache.TryGetValue(query, out var entry) && entry.ExpiresAt > timeProvider.GetUtcNow() ? entry.Offers : null;

    private async Task WaitForTurnAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (now < _pausedUntil)
            {
                throw new HttpRequestException($"avtoticket.uz is paused until {_pausedUntil:u} after an error response.");
            }

            if (_nextRequestAt > now)
            {
                await Task.Delay(_nextRequestAt - now, timeProvider, cancellationToken);
            }

            _nextRequestAt = timeProvider.GetUtcNow() + options.Value.RequestSpacing;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IReadOnlyList<TicketOffer>> LoadAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        var date = query.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, TripsUrl)
        {
            Content = JsonContent.Create(new { date, from = query.FromCode, to = query.ToCode, days = 3 }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.Token);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.AcceptLanguage.ParseAdd("uz");

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // Do not keep knocking when the site refuses: honour its wait time, or back off for a minute.
            var retryAfter = response.Headers.RetryAfter;
            var now = timeProvider.GetUtcNow();
            _pausedUntil = now + (retryAfter?.Delta ?? (retryAfter?.Date - now) ?? DefaultPause);
            throw new HttpRequestException(
                response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "avtoticket.uz rejected the token. Update Avtoticket:Token.",
                    // Seen live: the site turns away requests that do not come from its own pages.
                    HttpStatusCode.Forbidden => "avtoticket.uz refused access. The bot needs the site owner's permission.",
                    _ => $"avtoticket.uz answered {(int)response.StatusCode}.",
                },
                inner: null,
                response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<TripsResponse>(Json, cancellationToken);
        var day = body is { Success: true } ? body.Data?.FirstOrDefault(d => d.Name == date) : null;

        // "count" is not used: the site sends days with a count but no trips.
        return day is null
            ? throw new InvalidDataException($"avtoticket.uz sent no data for {date}.")
            : [.. day.Trips.Select(ToOffer)];
    }

    private static TicketOffer ToOffer(Trip trip)
    {
        var departure = ParseLocal(trip.DepartureAt);
        // The site often repeats the departure as the arrival, which means it is unknown.
        var arrival = trip.ArriveAt is null ? (DateTimeOffset?)null : ParseLocal(trip.ArriveAt);
        return new TicketOffer(
            trip.Id.ToString(CultureInfo.InvariantCulture),
            "Avtoticket.uz",
            string.Join(", ", new[] { trip.RouteNameUz, trip.BusModelName }.Where(s => !string.IsNullOrWhiteSpace(s))),
            departure,
            arrival > departure ? arrival : null,
            Catalog.StandardBusClass,
            trip.Price,
            Math.Max(0, trip.Seats - trip.SoldSeats));
    }

    private static DateTimeOffset ParseLocal(string text) =>
        new(DateTime.ParseExact(text, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), TashkentOffset);

    // Required members make a changed response format an error instead of "no seats".
    private sealed record TripsResponse(bool Success, List<Day>? Data);

    private sealed class Day
    {
        public required string Name { get; init; }
        public required List<Trip> Trips { get; init; }
    }

    private sealed class Trip
    {
        public required long Id { get; init; }
        public required string DepartureAt { get; init; }
        public string? ArriveAt { get; init; }
        public required int Seats { get; init; }
        public required int SoldSeats { get; init; }
        public required decimal Price { get; init; }
        public string? RouteNameUz { get; init; }
        public string? BusModelName { get; init; }
    }
}
