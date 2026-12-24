using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

/// <summary>Bus tickets from avtoticket.uz, as its own trip page shows them.</summary>
public sealed class AvtoticketProvider(IAvtoticketSite site, IOptions<AvtoticketOptions> options, TimeProvider timeProvider)
    : WebsiteProvider(options.Value.CacheDuration, options.Value.RequestSpacing, timeProvider)
{
    /// <summary>Both occur on one page: the carriers' systems differ.</summary>
    private static readonly string[] TimeFormats = ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm"];

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public override string Name => "avtoticket";
    public override TransportType Transport => TransportType.Bus;
    protected override string Site => "avtoticket.uz";

    public override bool Serves(string cityCode) => BusStops.All.Any(s => s.Code == cityCode);

    protected override Task<string> LoadAsync(TicketQuery query, CancellationToken cancellationToken) =>
        site.LoadTripsAsync(query, cancellationToken);

    protected override IReadOnlyList<TicketOffer> Parse(string body, TicketQuery query)
    {
        var date = query.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var trips = JsonSerializer.Deserialize<TripsResponse>(body, Json);
        var day = trips is { Success: true } ? trips.Data?.FirstOrDefault(d => d.Name == date) : null;

        // "count" is not used: the site sends days with a count but no trips.
        return day is null
            ? throw new InvalidDataException($"avtoticket.uz sent no data for {date}.")
            : [.. day.Trips.Select(ToOffer)];
    }

    private static TicketOffer ToOffer(Trip trip)
    {
        var departure = ParseTashkentTime(trip.DepartureAt, TimeFormats);
        // The site often repeats the departure as the arrival, which means it is unknown.
        var arrival = trip.ArriveAt is null ? (DateTimeOffset?)null : ParseTashkentTime(trip.ArriveAt, TimeFormats);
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
