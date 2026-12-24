using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Providers.Fake;

namespace TicketRadar.UnitTests;

public class FakeProviderTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2027-01-01T00:00:00Z"));
    private readonly IOptions<FakeProviderOptions> _options = Options.Create(new FakeProviderOptions());

    private ITicketProvider Create(TransportType transport) => transport switch
    {
        TransportType.Train => new FakeTrainProvider(_options, _time),
        TransportType.Flight => new FakeFlightProvider(_options, _time),
        _ => new FakeBusProvider(_options, _time),
    };

    [Theory]
    [InlineData(TransportType.Train)]
    [InlineData(TransportType.Flight)]
    [InlineData(TransportType.Bus)]
    public async Task Offers_are_valid_marked_as_test_and_stable_within_a_period(TransportType transport)
    {
        var provider = Create(transport);
        var query = new TicketQuery(transport, "TAS", "SKD", new(2027, 1, 10));

        var first = await provider.SearchAsync(query, TestContext.Current.CancellationToken);
        var again = await provider.SearchAsync(query, TestContext.Current.CancellationToken);

        Assert.NotEmpty(first);
        Assert.Equal(first, again);
        Assert.Equal(first.Count, first.Select(o => o.OfferKey).Distinct().Count());
        Assert.All(first, o =>
        {
            Assert.Contains("TEST", o.Carrier);
            Assert.Equal(query.Date, DateOnly.FromDateTime(o.Departure.DateTime));
            Assert.True(o.Arrival > o.Departure);
            Assert.Contains(o.FareClass, Catalog.FareClassesFor(transport));
        });
    }

    [Fact]
    public async Task Seats_appear_and_disappear_while_keys_and_prices_stay()
    {
        var provider = Create(TransportType.Train);
        var query = new TicketQuery(TransportType.Train, "TAS", "SKD", new(2027, 1, 10));
        var snapshots = new List<IReadOnlyList<TicketOffer>>();
        for (var i = 0; i < 20; i++)
        {
            snapshots.Add(await provider.SearchAsync(query, TestContext.Current.CancellationToken));
            _time.Advance(_options.Value.ChangeInterval);
        }

        Assert.All(snapshots, s => Assert.Equal(snapshots[0].Select(o => (o.OfferKey, o.Price)), s.Select(o => (o.OfferKey, o.Price))));
        var seats = snapshots.Select(s => s[0].SeatsAvailable).ToList();
        Assert.Contains(seats, s => s == 0);
        Assert.Contains(seats, s => s > 0);
    }
}
