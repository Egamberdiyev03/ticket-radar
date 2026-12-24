using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

/// <summary>Bus tickets from avtoticket.uz, as its own trip page shows them.</summary>
public sealed class AvtoticketProvider(IAvtoticketSite site, IOptions<AvtoticketOptions> options, TimeProvider timeProvider)
    : ITicketProvider
{
    private static readonly TimeSpan FirstPause = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestPause = TimeSpan.FromHours(1);
    private static readonly TimeSpan TashkentOffset = TimeSpan.FromHours(5);

    /// <summary>Both occur on one page: the carriers' systems differ.</summary>
    private static readonly string[] TimeFormats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm"];

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private readonly ConcurrentDictionary<TicketQuery, (DateTimeOffset ExpiresAt, IReadOnlyList<TicketOffer> Offers)> _cache = [];
    private readonly ConcurrentDictionary<TicketQuery, DateTimeOffset> _unreadableUntil = [];
    private readonly SemaphoreSlim _gate = new(1);
    private DateTimeOffset _nextRequestAt;
    private DateTimeOffset _pausedUntil;
    private int _refusals;

    public string Name => "avtoticket";
    public TransportType Transport => TransportType.Bus;

    public bool Serves(string cityCode) => BusStops.All.Any(s => s.Code == cityCode);

    public async Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        if (FromCache(query) is { } cached)
        {
            return cached;
        }

        if (_unreadableUntil.TryGetValue(query, out var until))
        {
            if (until > timeProvider.GetUtcNow())
            {
                throw new InvalidDataException($"avtoticket.uz sent an unreadable answer; next visit after {until:u}.");
            }

            _unreadableUntil.TryRemove(query, out _);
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
                throw new AvtoticketRefusedException($"avtoticket.uz is paused until {_pausedUntil:u} after a refusal.");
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
        string body;
        try
        {
            body = await site.LoadTripsAsync(query, cancellationToken);
            _refusals = 0;
        }
        catch (AvtoticketRefusedException refusal)
        {
            // Do not keep knocking when the site refuses: honour its wait time, or wait longer after each refusal.
            var pause = refusal.RetryAfter ?? FirstPause * Math.Pow(2, Math.Min(_refusals, 10));
            _refusals++;
            _pausedUntil = timeProvider.GetUtcNow() + (pause < LongestPause ? pause : LongestPause);
            throw;
        }

        try
        {
            return Parse(body, query.Date);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidDataException)
        {
            // Loading the same page again at once would not make it readable.
            _unreadableUntil[query] = timeProvider.GetUtcNow() + options.Value.CacheDuration;
            throw new InvalidDataException($"avtoticket.uz sent trips the bot cannot read: {exception.Message}", exception);
        }
    }

    private static List<TicketOffer> Parse(string body, DateOnly travelDate)
    {
        var date = travelDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var trips = JsonSerializer.Deserialize<TripsResponse>(body, Json);
        var day = trips is { Success: true } ? trips.Data?.FirstOrDefault(d => d.Name == date) : null;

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
            // The site merges several carriers' systems, and each numbers its trips separately.
            string.Create(CultureInfo.InvariantCulture, $"{trip.ApiId}-{trip.Id}"),
            "Avtoticket.uz",
            string.Join(", ", new[] { trip.RouteNameUz, trip.BusModelName }.Where(s => !string.IsNullOrWhiteSpace(s))),
            departure,
            arrival > departure ? arrival : null,
            Catalog.StandardBusClass,
            trip.Price,
            Math.Max(0, trip.Seats - trip.SoldSeats));
    }

    private static DateTimeOffset ParseLocal(string text) =>
        new(DateTime.ParseExact(text, TimeFormats, CultureInfo.InvariantCulture), TashkentOffset);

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
        public int ApiId { get; init; }
        public required string DepartureAt { get; init; }
        public string? ArriveAt { get; init; }
        public required int Seats { get; init; }
        public required int SoldSeats { get; init; }
        public required decimal Price { get; init; }
        public string? RouteNameUz { get; init; }
        public string? BusModelName { get; init; }
    }
}
