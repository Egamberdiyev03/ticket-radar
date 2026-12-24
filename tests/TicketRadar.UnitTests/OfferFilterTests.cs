using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.UnitTests;

public class OfferFilterTests
{
    private static readonly OfferFilter Any = new(null, null, null, null);

    private static TicketOffer Offer(string time = "12:00", decimal price = 100_000, string fareClass = "Kupe", int seats = 1)
    {
        var departure = new DateTimeOffset(new DateOnly(2027, 1, 10).ToDateTime(TimeOnly.Parse(time)), TimeSpan.FromHours(5));
        return new TicketOffer("k", "c", "1", departure, departure.AddHours(3), fareClass, price, seats);
    }

    [Fact]
    public void Empty_filter_accepts_any_available_offer() => Assert.True(Any.Matches(Offer()));

    [Fact]
    public void Sold_out_offer_never_matches() => Assert.False(Any.Matches(Offer(seats: 0)));

    [Theory]
    [InlineData("05:59", false)]
    [InlineData("06:00", true)]
    [InlineData("12:00", true)]
    [InlineData("12:00:30", true)]
    [InlineData("12:01", false)]
    public void Time_bounds_are_inclusive(string time, bool expected) =>
        Assert.Equal(expected, (Any with { TimeFrom = new(6, 0), TimeTo = new(12, 0) }).Matches(Offer(time)));

    [Theory]
    [InlineData(99_999, true)]
    [InlineData(100_000, true)]
    [InlineData(100_001, false)]
    public void Max_price_is_inclusive(int price, bool expected) =>
        Assert.Equal(expected, (Any with { MaxPrice = 100_000 }).Matches(Offer(price: price)));

    [Fact]
    public void Fare_class_ignores_case()
    {
        Assert.True((Any with { FareClass = "kupe" }).Matches(Offer()));
        Assert.False((Any with { FareClass = "SV" }).Matches(Offer()));
    }

    [Fact]
    public void Time_is_compared_in_the_departure_citys_offset()
    {
        // 23:00 in Tashkent is 18:00 UTC.
        Assert.True((Any with { TimeFrom = new(22, 0) }).Matches(Offer("23:00")));
    }
}
