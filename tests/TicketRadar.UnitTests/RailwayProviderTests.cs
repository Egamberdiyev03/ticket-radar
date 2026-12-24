using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Providers.Railway;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.UnitTests;

public class RailwayProviderTests
{
    // Trimmed from real responses of 2026-12-24.
    private const string Body = """
        { "data": { "directions": { "forward": { "trains": [
          { "type": "YQH", "number": "762Ж", "departureDate": "29.12.2026 06:10", "arrivalDate": "29.12.2026 08:23",
            "brand": " Jaloliddin Manguberdi", "comment": null, "cars": [
              { "type": "O'rindiqli", "freeSeats": 205, "tariffs": [
                { "classServiceType": "1С", "freeSeats": 52, "tariff": 455000 },
                { "classServiceType": "2Е", "freeSeats": 153, "tariff": 311000 } ] } ] },
          { "type": "TY", "number": "054Ф", "departureDate": "29.12.2026 16:00", "arrivalDate": "30.12.2026 08:37",
            "brand": "Tezyurar", "comment": null, "cars": [
              { "type": "Plaskartli", "freeSeats": 21, "tariffs": [ { "classServiceType": "3П", "freeSeats": 0, "tariff": 258610 } ] },
              { "type": "SV", "freeSeats": 1, "tariffs": [ { "classServiceType": "1Л", "freeSeats": 0, "tariff": 320060 } ] } ] },
          { "type": "YTH", "number": "764Ф", "departureDate": "29.12.2026 06:33", "arrivalDate": "29.12.2026 08:46",
            "brand": "Afrosiyob", "comment": null, "cars": [] },
          { "type": "TY", "number": "302З", "departureDate": "29.12.2026 14:48", "arrivalDate": "29.12.2026 19:10",
            "brand": "Yo'lovchi", "comment": "Chiptalarni faqat kassalarda sotib olish mumkin", "cars": [
              { "type": "Kupe", "freeSeats": 4, "tariffs": [ { "classServiceType": "2К", "freeSeats": 0, "tariff": 188820 } ] } ] }
        ] } } }, "error": null }
        """;

    private static readonly TicketQuery Query = new(TransportType.Train, "TAS", "SKD", new(2026, 12, 29));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-24T09:00:00Z"));
    private readonly StubSite _site = new();
    private readonly RailwayProvider _provider;

    public RailwayProviderTests() =>
        _provider = new RailwayProvider(_site, Options.Create(new RailwayOptions()), _time);

    [Fact]
    public async Task Reads_seats_as_the_site_shows_them()
    {
        var offers = await _provider.SearchAsync(Query, Ct);

        Assert.Equal(("2900000", "2900700", Query.Date), Assert.Single(_site.Searches));
        // High-speed trains by service class, others by car type; nothing for sold-out or office-only trains.
        Assert.Equal(
            [("Biznes", 455_000m, 52), ("Ekonom", 311_000m, 153), ("Platskart", 258_610m, 21), ("SV", 320_060m, 1)],
            offers.Select(o => (o.FareClass, o.Price, o.SeatsAvailable)));
        Assert.All(offers, o => Assert.Contains(o.FareClass, Catalog.FareClassesFor(TransportType.Train)));
        Assert.Equal(offers.Count, offers.Select(o => o.OfferKey).Distinct().Count());
        Assert.Equal("762Ж Jaloliddin Manguberdi", offers[0].TripNumber);
        Assert.Equal(DateTimeOffset.Parse("2026-12-29T06:10:00+05:00"), offers[0].Departure);
        Assert.Equal(DateTimeOffset.Parse("2026-12-30T08:37:00+05:00"), offers[2].Arrival);
    }

    [Fact]
    public async Task Day_without_trains_has_no_offers()
    {
        _site.Respond = () => """{"data":{"directions":{}},"error":null}""";
        Assert.Empty(await _provider.SearchAsync(Query, Ct));
    }

    [Fact]
    public async Task Date_that_is_not_on_sale_yet_has_no_offers()
    {
        _site.Respond = () => null;
        Assert.Empty(await _provider.SearchAsync(Query, Ct));
    }

    [Theory]
    [InlineData("upstream request failed")]
    [InlineData("""{ "data": null, "error": { "message": "x" } }""")]
    [InlineData("""{ "data": { } }""")]
    [InlineData("""{ "data": { "directions": { "forward": { } } } }""")]
    [InlineData("""{ "data": { "directions": { "forward": { "trains": [ { "number": "1" } ] } } } }""")]
    public async Task Unexpected_answers_are_errors_not_empty_results(string body)
    {
        _site.Respond = () => body;
        await Assert.ThrowsAsync<InvalidDataException>(() => _provider.SearchAsync(Query, Ct));
    }

    [Fact]
    public async Task Site_is_asked_at_most_every_three_minutes_for_a_route()
    {
        await _provider.SearchAsync(Query, Ct);
        _time.Advance(TimeSpan.FromSeconds(179));
        await _provider.SearchAsync(Query, Ct);
        Assert.Single(_site.Searches);

        _time.Advance(TimeSpan.FromSeconds(1));
        await _provider.SearchAsync(Query, Ct);
        Assert.Equal(2, _site.Searches.Count);
    }

    [Fact]
    public async Task Refusal_pauses_every_route()
    {
        _site.Respond = () => throw new SiteRefusedException("Temporarily blocked!");
        await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query, Ct));
        _time.Advance(TimeSpan.FromSeconds(59));
        await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query with { ToCode = "BHK" }, Ct));
        Assert.Single(_site.Searches);
    }

    [Fact]
    public void Serves_exactly_the_train_cities_of_the_catalog()
    {
        Assert.Equal(
            Catalog.CitiesFor(TransportType.Train).Select(c => c.Code).Order(),
            RailwayStation.All.Select(s => s.CityCode).Order());
        Assert.False(_provider.Serves("1726"));
    }

    private sealed class StubSite : IRailwaySite
    {
        public List<(string From, string To, DateOnly Date)> Searches { get; } = [];
        public Func<string?> Respond { get; set; } = () => Body;

        public Task<string?> LoadTrainsAsync(
            RailwayStation from, RailwayStation to, DateOnly date, CancellationToken cancellationToken)
        {
            Searches.Add((from.SiteCode, to.SiteCode, date));
            return Task.FromResult(Respond());
        }
    }
}
