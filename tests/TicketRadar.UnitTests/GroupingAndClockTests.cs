using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;

namespace TicketRadar.UnitTests;

public class GroupingAndClockTests
{
    private static Subscription Sub(string to = "SKD", int day = 10, decimal? maxPrice = null) => new()
    {
        Transport = TransportType.Train, FromCode = "TAS", ToCode = to, TravelDate = new(2027, 1, day), MaxPrice = maxPrice,
    };

    [Fact]
    public void Same_route_and_date_share_a_group_even_with_different_filters()
    {
        var groups = SubscriptionGrouping.ByQuery([Sub(), Sub(maxPrice: 5), Sub(to: "BHK"), Sub(day: 11)]);

        Assert.Equal(3, groups.Count);
        Assert.Equal(2, groups[Sub().ToQuery()].Count);
    }

    [Theory]
    [InlineData("2027-01-10T18:59:00Z", 10)]
    [InlineData("2027-01-10T19:00:00Z", 11)]
    public void Today_changes_at_midnight_in_tashkent(string utc, int expectedDay) =>
        Assert.Equal(new DateOnly(2027, 1, expectedDay), LocalClock.Today(new FakeTimeProvider(DateTimeOffset.Parse(utc))));

    [Fact]
    public void Draft_gives_a_query_only_when_complete()
    {
        var draft = new SearchDraft { Transport = TransportType.Bus, FromCode = "TAS", ToCode = "SKD" };

        Assert.False(draft.TryGetQuery(out _));
        Assert.True((draft with { Date = new(2027, 1, 10) }).TryGetQuery(out var query));
        Assert.Equal("SKD", query.ToCode);
    }
}
