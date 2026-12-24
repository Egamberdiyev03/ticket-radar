using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Providers.Avtoticket;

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
              { "id": 131048, "status": 10, "departure_at": "2026-12-24 21:15:00", "arrive_at": "2026-12-24 21:15:00",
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
    private readonly StubHandler _site = new();
    private readonly AvtoticketProvider _provider;

    public AvtoticketProviderTests() => _provider = new AvtoticketProvider(
        new HttpClient(_site),
        Options.Create(new AvtoticketOptions
        {
            Token = "test-token",
        }),
        _time);

    [Fact]
    public async Task Sends_the_sites_request_and_reads_free_seats()
    {
        var offers = await _provider.SearchAsync(Query, Ct);

        var (authorization, body) = Assert.Single(_site.Requests);
        Assert.Equal("Bearer test-token", authorization);
        var sent = JsonDocument.Parse(body).RootElement;
        Assert.Equal("2026-12-24", sent.GetProperty("date").GetString());
        Assert.Equal("1726", sent.GetProperty("from").GetString());
        Assert.Equal("1710220866", sent.GetProperty("to").GetString());
        Assert.Equal(3, sent.GetProperty("days").GetInt32());

        Assert.Equal([0, 3], offers.Select(o => o.SeatsAvailable));
        Assert.Equal("131048", offers[1].OfferKey);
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

        _time.Advance(TimeSpan.FromSeconds(3));
        await second;
        Assert.Equal(2, _site.Requests.Count);
    }

    [Fact]
    public async Task Refusal_pauses_requests_for_as_long_as_the_site_asks()
    {
        _site.Respond = () => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90)) },
        };
        await Assert.ThrowsAsync<HttpRequestException>(() => _provider.SearchAsync(Query, Ct));
        _time.Advance(TimeSpan.FromSeconds(89));
        await Assert.ThrowsAsync<HttpRequestException>(() => _provider.SearchAsync(Query, Ct));
        Assert.Single(_site.Requests);

        _site.Respond = null;
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.NotEmpty(await _provider.SearchAsync(Query, Ct));
    }

    [Fact]
    public async Task Rejected_token_is_named_in_the_error_without_its_value()
    {
        _site.Respond = () => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => _provider.SearchAsync(Query, Ct));
        Assert.Contains("Avtoticket:Token", error.Message);
        Assert.DoesNotContain("test-token", error.ToString());
    }

    [Fact]
    public async Task Refused_access_asks_for_permission()
    {
        _site.Respond = () => new HttpResponseMessage(HttpStatusCode.Forbidden);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => _provider.SearchAsync(Query, Ct));
        Assert.Contains("permission", error.Message);
    }

    [Theory]
    [InlineData("""{ "success": false, "data": null }""")]
    [InlineData("""{ "success": true, "data": [] }""")]
    [InlineData("""{ "success": true, "data": [ { "name": "2026-12-24", "trips": [ { "id": 1 } ] } ] }""")]
    public async Task Unexpected_answers_are_errors_not_empty_results(string body)
    {
        _site.Respond = () => Ok(body);
        await Assert.ThrowsAnyAsync<Exception>(() => _provider.SearchAsync(Query, Ct));
    }

    [Fact]
    public void Serves_only_bus_stops()
    {
        Assert.True(_provider.Serves("1710220866"));
        Assert.False(_provider.Serves("SKD"));
    }

    private static HttpResponseMessage Ok(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class StubHandler : HttpMessageHandler
    {
        public List<(string? Authorization, string Body)> Requests { get; } = [];
        public Func<HttpResponseMessage>? Respond { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("https://wapi.avtoticket.uz/api/api-trips", request.RequestUri!.AbsoluteUri);
            Requests.Add((request.Headers.Authorization?.ToString(), await request.Content!.ReadAsStringAsync(cancellationToken)));
            return Respond?.Invoke() ?? Ok(Body);
        }
    }
}
