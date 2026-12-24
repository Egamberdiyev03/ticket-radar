using TicketRadar.Worker.Bot;

namespace TicketRadar.UnitTests;

public class InputParserTests
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    [Theory]
    [InlineData("31.12.2026", "2026-12-31")]
    [InlineData(" 5.1.2027 ", "2027-01-05")]
    [InlineData("2026-12-31", "2026-12-31")]
    [InlineData("24.12", "2026-12-24")]
    [InlineData("05.01", "2027-01-05")]
    [InlineData("01.12.2026", "2026-12-01")]
    [InlineData("31.02", null)]
    [InlineData("ertaga", null)]
    [InlineData("", null)]
    public void Reads_dates(string text, string? expected) =>
        Assert.Equal(expected is null ? null : DateOnly.Parse(expected), InputParser.Date(text, Today));

    [Theory]
    [InlineData("08:00-14:30", true)]
    [InlineData("8:00 – 14:30", true)]
    [InlineData("14:30-08:00", false)]
    [InlineData("08:00", false)]
    [InlineData("25:00-26:00", false)]
    public void Reads_time_ranges(string text, bool valid)
    {
        var range = InputParser.TimeRange(text);
        Assert.Equal(valid ? (new TimeOnly(8, 0), new TimeOnly(14, 30)) : null, range);
    }

    [Theory]
    [InlineData("250000", 250_000)]
    [InlineData("250 000", 250_000)]
    [InlineData("250.000", 250_000)]
    [InlineData("0", null)]
    [InlineData("-5", null)]
    [InlineData("arzon", null)]
    [InlineData("99999999999999999999999999999999999", null)]
    public void Reads_prices(string text, int? expected) =>
        Assert.Equal(expected, (int?)InputParser.Price(text));
}
