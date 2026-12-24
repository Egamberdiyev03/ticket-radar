using System.Text.Json;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Railway;

/// <summary>Train tickets from eticket.uzrailpass.uz (formerly eticket.railway.uz), as its own search shows them.</summary>
public sealed class RailwayProvider(IRailwaySite site, IOptions<RailwayOptions> options, TimeProvider timeProvider)
    : WebsiteProvider(options.Value.CacheDuration, options.Value.RequestSpacing, timeProvider)
{
    private const string TimeFormat = "dd.MM.yyyy HH:mm";
    private const string NoTrains = """{"data":{"directions":{}}}""";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public override string Name => "railway";
    public override TransportType Transport => TransportType.Train;
    protected override string Site => "eticket.uzrailpass.uz";

    public override bool Serves(string cityCode) => RailwayStation.Find(cityCode) is not null;

    protected override async Task<string> LoadAsync(TicketQuery query, CancellationToken cancellationToken) =>
        await site.LoadTrainsAsync(
            RailwayStation.Find(query.FromCode)!, RailwayStation.Find(query.ToCode)!, query.Date, cancellationToken) ?? NoTrains;

    protected override IReadOnlyList<TicketOffer> Parse(string body, TicketQuery query)
    {
        var directions = JsonSerializer.Deserialize<TrainsResponse>(body, Json)?.Data?.Directions
            ?? throw new InvalidDataException("There is no train list.");

        // The site leaves the direction out when no train runs that day.
        return directions.Forward is null ? [] : [.. directions.Forward.Trains.SelectMany(ToOffers)];
    }

    private static IEnumerable<TicketOffer> ToOffers(Train train)
    {
        // A comment replaces the site's buy button, for example when only ticket offices sell the train.
        if (!string.IsNullOrWhiteSpace(train.Comment))
        {
            return [];
        }

        var number = train.Number.Trim();
        var departure = ParseTashkentTime(train.DepartureDate, TimeFormat);
        var arrival = ParseTashkentTime(train.ArrivalDate, TimeFormat);
        TicketOffer Offer(string key, string fareClass, decimal price, int seats) => new(
            $"{number}-{key}", "O'zbekiston temir yo'llari", $"{number} {train.Brand?.Trim()}".TrimEnd(),
            departure, arrival, fareClass, price, seats);

        // Only high-speed trains tell seats apart by service class; elsewhere those counts are often zero
        // while the car type has seats, and the site shows the car type with its lowest price.
        return IsHighSpeed(number)
            ? train.Cars.SelectMany(c => c.Tariffs).GroupBy(t => t.ClassServiceType).Select(g => Offer(
                g.Key, ServiceClass(g.Key), g.Min(t => t.Tariff), g.Sum(t => t.FreeSeats)))
            : train.Cars.Where(c => c.Tariffs.Count > 0).GroupBy(c => c.Type).Select(g => Offer(
                g.Key, CarClass(g.Key), g.SelectMany(c => c.Tariffs).Min(t => t.Tariff), g.Sum(c => c.FreeSeats)));
    }

    /// <summary>Trains 751–788, the site's own rule.</summary>
    private static bool IsHighSpeed(string number) =>
        int.TryParse(string.Concat(number.TakeWhile(char.IsAsciiDigit)), out var digits) && digits is >= 751 and <= 788;

    /// <summary>The site writes the class with Cyrillic letters, sometimes with Latin ones that look the same.</summary>
    private static string ServiceClass(string code) => code.ToUpperInvariant() switch
    {
        "2Е" or "2E" => Catalog.EconomyTrainClass,
        "1С" or "1C" => Catalog.BusinessTrainClass,
        "1В" or "1B" => Catalog.VipTrainClass,
        _ => code,
    };

    private static string CarClass(string type) => type == "Plaskartli" ? Catalog.OpenSleeperClass : type;

    // Required members make a changed response format an error instead of "no seats".
    private sealed record TrainsResponse(TrainsData? Data);

    private sealed record TrainsData(Directions? Directions);

    private sealed record Directions(Direction? Forward);

    private sealed class Direction
    {
        public required List<Train> Trains { get; init; }
    }

    private sealed class Train
    {
        public required string Number { get; init; }
        public string? Brand { get; init; }
        public required string DepartureDate { get; init; }
        public required string ArrivalDate { get; init; }
        public required List<Car> Cars { get; init; }
        public string? Comment { get; init; }
    }

    private sealed class Car
    {
        public required string Type { get; init; }
        public required int FreeSeats { get; init; }
        public required List<CarTariff> Tariffs { get; init; }
    }

    private sealed class CarTariff
    {
        public required string ClassServiceType { get; init; }
        public required int FreeSeats { get; init; }
        public required decimal Tariff { get; init; }
    }
}
