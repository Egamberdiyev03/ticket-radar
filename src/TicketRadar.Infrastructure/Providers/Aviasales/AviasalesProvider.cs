using System.Text.Json;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Aviasales;

/// <summary>
/// Flight prices that Aviasales users found in the last 48 hours. The source does not know whether
/// seats are left, so offers carry no seat count, and rarely searched routes may have no prices.
/// </summary>
public sealed class AviasalesProvider(IAviasalesApi api, IOptions<AviasalesOptions> options, TimeProvider timeProvider)
    : WebsiteProvider(options.Value.CacheDuration, options.Value.RequestSpacing, timeProvider)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>Airlines common on the catalog's routes; others are shown by their code.</summary>
    private static readonly Dictionary<string, string> Airlines = new()
    {
        ["HY"] = "Uzbekistan Airways",
        ["HH"] = "Qanot Sharq",
        ["C6"] = "Centrum Air",
        ["TK"] = "Turkish Airlines",
        ["PC"] = "Pegasus",
        ["SU"] = "Aeroflot",
        ["S7"] = "S7 Airlines",
        ["U6"] = "Ural Airlines",
        ["FZ"] = "flydubai",
        ["EK"] = "Emirates",
        ["KC"] = "Air Astana",
    };

    public override string Name => "aviasales";
    public override TransportType Transport => TransportType.Flight;
    protected override string Site => "api.travelpayouts.com";

    /// <summary>The catalog's flight cities already use IATA codes.</summary>
    public override bool Serves(string cityCode) =>
        Catalog.FindCity(cityCode)?.Transports.Contains(TransportType.Flight) == true;

    protected override Task<string> LoadAsync(TicketQuery query, CancellationToken cancellationToken) =>
        api.LoadPricesAsync(query, cancellationToken);

    protected override IReadOnlyList<TicketOffer> Parse(string body, TicketQuery query)
    {
        using var document = JsonDocument.Parse(body);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True)
        {
            throw new InvalidDataException($"The API reported an error: {body[..Math.Min(body.Length, 200)]}");
        }

        var answer = document.RootElement.Deserialize<PricesResponse>(Json)!;
        // A price in another currency would be shown as so'm and pass the user's price limit.
        if (answer.Currency is { } currency && !currency.Equals(AviasalesApi.Currency, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Prices came in '{currency}'.");
        }

        return [.. answer.Data.Select(t => ToOffer(t, query))
            .Where(o => DateOnly.FromDateTime(o.Departure.DateTime) == query.Date)
            .OrderBy(o => o.Price)];
    }

    private static TicketOffer ToOffer(Ticket ticket, TicketQuery query)
    {
        var departure = TimeZoneInfo.ConvertTime(ticket.DepartureAt, Zone(query.FromCode));
        var number = $"{ticket.Airline}-{ticket.FlightNumber}";
        return new TicketOffer(
            $"{number}|{query.Date:yyyy-MM-dd}",
            Airlines.GetValueOrDefault(ticket.Airline, ticket.Airline),
            $"{number} ({(ticket.Transfers == 0 ? "to'g'ridan-to'g'ri" : $"{ticket.Transfers} ta almashish")})",
            departure,
            ticket.DurationTo is > 0 and var minutes
                ? TimeZoneInfo.ConvertTime(departure.AddMinutes(minutes), Zone(query.ToCode))
                : null,
            Catalog.CheapestFlightClass,
            ticket.Price,
            SeatsAvailable: null,
            SearchPage(ticket.Link));
    }

    private static TimeZoneInfo Zone(string cityCode) =>
        TimeZoneInfo.FindSystemTimeZoneById(Catalog.FindCity(cityCode)!.TimeZoneId);

    /// <summary>The path opens a fresh search; the long query after it only marks the old result.</summary>
    private static string? SearchPage(string? link) =>
        link?.StartsWith("/search/", StringComparison.Ordinal) == true
            ? "https://www.aviasales.com" + link.Split('?')[0]
            : null;

    // Required members make a changed response format an error instead of "no prices".
    private sealed class PricesResponse
    {
        public required List<Ticket> Data { get; init; }
        public string? Currency { get; init; }
    }

    private sealed class Ticket
    {
        public required string Airline { get; init; }

        /// <summary>Text or a number, depending on the endpoint's version.</summary>
        public required JsonElement FlightNumber { get; init; }
        public required DateTimeOffset DepartureAt { get; init; }
        public required decimal Price { get; init; }
        public required int Transfers { get; init; }
        public int? DurationTo { get; init; }
        public string? Link { get; init; }
    }
}
