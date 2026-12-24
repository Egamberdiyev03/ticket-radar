using System.Net;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Providers.Aviasales;
using TicketRadar.Infrastructure.Providers.Web;
using TicketRadar.Worker.Bot;

namespace TicketRadar.UnitTests;

public class AviasalesProviderTests
{
    // Written from the API's documentation, not recorded from a real answer.
    private const string Body = """
        { "success": true, "currency": "uzs", "data": [
          { "origin": "TAS", "destination": "IST", "price": 2900000, "airline": "TK", "flight_number": "371",
            "departure_at": "2026-12-29T09:30:00+05:00", "transfers": 1, "duration": 420, "duration_to": 420,
            "link": "/search/TAS2912IST1?t=TK1&search_date=24122026" },
          { "origin": "TAS", "destination": "IST", "price": 2450000, "airline": "HY", "flight_number": 271,
            "departure_at": "2026-12-29T02:10:00Z", "transfers": 0, "duration_to": 320, "link": "https://elsewhere.example/" },
          { "origin": "TAS", "destination": "IST", "price": 1000000, "airline": "HY", "flight_number": "273",
            "departure_at": "2026-12-30T07:10:00+05:00", "transfers": 0 } ] }
        """;

    private static readonly TicketQuery Query = new(TransportType.Flight, "TAS", "IST", new(2026, 12, 29));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-24T09:00:00Z"));
    private readonly IOptions<AviasalesOptions> _options = Options.Create(new AviasalesOptions { Token = " secret\n" });
    private readonly StubServer _server = new();
    private readonly AviasalesProvider _provider;

    public AviasalesProviderTests() =>
        _provider = new AviasalesProvider(new AviasalesApi(_options, _server), _options, _time);

    [Fact]
    public async Task Reads_prices_of_the_day_without_claiming_seats()
    {
        var offers = await _provider.SearchAsync(Query, Ct);

        Assert.Equal([2_450_000m, 2_900_000m], offers.Select(o => o.Price));
        Assert.All(offers, o => Assert.Null(o.SeatsAvailable));
        Assert.All(offers, o => Assert.Contains(o.FareClass, Catalog.FareClassesFor(TransportType.Flight)));
        Assert.Equal(("Uzbekistan Airways", "HY-271 (to'g'ridan-to'g'ri)"), (offers[0].Carrier, offers[0].TripNumber));
        Assert.Equal(new DateTime(2026, 12, 29, 7, 10, 0), offers[0].Departure.DateTime);
        Assert.Equal(new DateTime(2026, 12, 29, 10, 30, 0), offers[0].Arrival!.Value.DateTime);
        Assert.Null(offers[0].Url);
        Assert.Equal("https://www.aviasales.com/search/TAS2912IST1", offers[1].Url);
        Assert.True(new OfferFilter(null, null, null, 2_500_000).Matches(offers[0]));
    }

    [Fact]
    public async Task Message_tells_to_check_the_site()
    {
        var text = Texts.Offers(await _provider.SearchAsync(Query, Ct));
        Assert.Contains("saytda tekshiring", text);
        Assert.DoesNotContain("ta joy", text);
    }

    [Fact]
    public async Task Token_travels_in_a_header_only()
    {
        await _provider.SearchAsync(Query, Ct);

        var request = Assert.Single(_server.Requests);
        Assert.Equal("secret", Assert.Single(request.Headers.GetValues("X-Access-Token")));
        Assert.DoesNotContain("secret", request.RequestUri!.AbsoluteUri);
        Assert.StartsWith(
            "https://api.travelpayouts.com/aviasales/v3/prices_for_dates?origin=TAS&destination=IST&departure_at=2026-12-29&",
            request.RequestUri.AbsoluteUri);
    }

    [Fact]
    public async Task No_known_prices_means_no_offers()
    {
        _server.Body = """{ "success": true, "data": [], "currency": "uzs" }""";
        Assert.Empty(await _provider.SearchAsync(Query, Ct));
    }

    [Theory]
    [InlineData("oops")]
    [InlineData("[]")]
    [InlineData("""{ "success": false, "data": {}, "error": "bad currency" }""")]
    [InlineData("""{ "success": true }""")]
    [InlineData("""{ "success": true, "data": [], "currency": "rub" }""")]
    [InlineData("""{ "success": true, "data": [ { "price": 1 } ] }""")]
    public async Task Unexpected_answers_are_errors_not_empty_results(string body)
    {
        _server.Body = body;
        await Assert.ThrowsAsync<InvalidDataException>(() => _provider.SearchAsync(Query, Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Refusal_pauses_every_route(HttpStatusCode status)
    {
        _server.Status = status;
        await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query, Ct));
        await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query with { ToCode = "DXB" }, Ct));
        Assert.Single(_server.Requests);
    }

    [Fact]
    public void Serves_flight_cities_only()
    {
        Assert.True(_provider.Serves("IST"));
        Assert.False(_provider.Serves("KHV"));
        Assert.False(_provider.Serves("1726"));
    }

    private sealed class StubServer : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public string Body { get; set; } = AviasalesProviderTests.Body;
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }
}
