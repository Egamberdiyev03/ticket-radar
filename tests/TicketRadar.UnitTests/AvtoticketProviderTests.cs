using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Providers.Avtoticket;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.UnitTests;

public class AvtoticketProviderTests
{
    // Trimmed from a real response; sold_seats of the second trip was lowered to leave seats.
    private const string Body = """
        {
          "success": true,
          "data": [
            { "name": "2026-12-23", "count": 0, "trips": [] },
            { "name": "2026-12-24", "count": 2, "trips": [
              { "id": 130579, "status": 10, "departure_at": "2026-12-24 21:00:00", "arrive_at": "2026-12-24 21:00:00",
                "seats": 51, "sold_seats": 51, "price": 140000, "bus_model_name": "YUTONG 51", "bus_logo": null,
                "route_name_uz": "Toshkent - G'uzor" },
              { "id": 131048, "api_id": 5, "status": 10, "departure_at": "2026-12-24 21:15", "arrive_at": "2026-12-24 21:15:00",
                "seats": 51, "sold_seats": 48, "price": 165000, "bus_model_name": "YUTONG 51", "bus_logo": null,
                "route_name_uz": "Toshkent - G'uzor" } ] },
            { "name": "2026-12-27", "count": 1, "trips": [] }
          ],
          "links": null,
          "errors": null
        }
        """;

    private static readonly TicketQuery Query = new(TransportType.Bus, "1726", "1710220866", new(2026, 12, 24));
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-24T09:00:00Z"));
    private readonly StubSite _site = new();
    private readonly AvtoticketProvider _provider;

    public AvtoticketProviderTests() =>
        _provider = new AvtoticketProvider(_site, Options.Create(new AvtoticketOptions()), _time);

    [Fact]
    public async Task Reads_free_seats_of_the_requested_day()
    {
        var offers = await _provider.SearchAsync(Query, Ct);

        Assert.Equal(Query, Assert.Single(_site.Requests));
        Assert.Equal([0, 3], offers.Select(o => o.SeatsAvailable));
        Assert.Equal("5-131048", offers[1].OfferKey);
        Assert.Equal(165_000, offers[1].Price);
        Assert.Equal(DateTimeOffset.Parse("2026-12-24T21:15:00+05:00"), offers[1].Departure);
        Assert.Null(offers[1].Arrival); // the site repeats the departure
    }

    [Fact]
    public async Task Answer_is_reused_until_the_cache_expires()
    {
        await _provider.SearchAsync(Query, Ct);
        _time.Advance(TimeSpan.FromSeconds(179));
        await _provider.SearchAsync(Query, Ct);
        Assert.Single(_site.Requests);

        _time.Advance(TimeSpan.FromSeconds(1));
        await _provider.SearchAsync(Query, Ct);
        Assert.Equal(2, _site.Requests.Count);
    }

    [Fact]
    public async Task Different_queries_are_spaced_out()
    {
        await _provider.SearchAsync(Query, Ct);
        var second = _provider.SearchAsync(Query with { FromCode = "1710220866", ToCode = "1726" }, Ct);
        Assert.Single(_site.Requests);

        _time.Advance(TimeSpan.FromSeconds(5));
        await second;
        Assert.Equal(2, _site.Requests.Count);
    }

    [Fact]
    public async Task Refusal_pauses_visits_for_as_long_as_the_site_asks()
    {
        _site.Respond = () => throw new SiteRefusedException("no", TimeSpan.FromSeconds(90));
        await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query, Ct));
        _time.Advance(TimeSpan.FromSeconds(89));
        await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query, Ct));
        Assert.Single(_site.Requests);

        _site.Respond = null;
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.NotEmpty(await _provider.SearchAsync(Query, Ct));
    }

    [Fact]
    public async Task Repeated_refusals_are_visited_less_and_less_up_to_an_hour_apart()
    {
        _site.Respond = () => throw new SiteRefusedException("no");
        foreach (var minutes in new[] { 1, 2, 4, 8, 16, 32, 60, 60 })
        {
            var before = _site.Requests.Count;
            await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query, Ct));
            _time.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            await Assert.ThrowsAsync<SiteRefusedException>(() => _provider.SearchAsync(Query, Ct));
            Assert.Equal(before + 1, _site.Requests.Count);
            _time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    [Theory]
    [InlineData("""{ "success": false, "data": null }""")]
    [InlineData("""{ "success": true, "data": [] }""")]
    [InlineData("""{ "success": true, "data": [ { "name": "2026-12-24", "trips": [ { "id": 1 } ] } ] }""")]
    public async Task Unexpected_answers_are_errors_not_empty_results(string body)
    {
        _site.Respond = () => body;
        await Assert.ThrowsAsync<InvalidDataException>(() => _provider.SearchAsync(Query, Ct));

        // An unreadable page is not reloaded on every polling cycle.
        _time.Advance(TimeSpan.FromSeconds(179));
        await Assert.ThrowsAsync<InvalidDataException>(() => _provider.SearchAsync(Query, Ct));
        Assert.Single(_site.Requests);

        _site.Respond = null;
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.NotEmpty(await _provider.SearchAsync(Query, Ct));
    }

    [Fact]
    public void Serves_only_bus_stops()
    {
        Assert.True(_provider.Serves("1710220866"));
        Assert.False(_provider.Serves("SKD"));
    }

    private sealed class StubSite : IAvtoticketSite
    {
        public List<TicketQuery> Requests { get; } = [];
        public Func<string>? Respond { get; set; }

        public Task<string> LoadTripsAsync(TicketQuery query, CancellationToken cancellationToken)
        {
            Requests.Add(query);
            return Task.FromResult(Respond?.Invoke() ?? Body);
        }
    }
}
