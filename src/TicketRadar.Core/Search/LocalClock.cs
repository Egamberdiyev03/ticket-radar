namespace TicketRadar.Core.Search;

public static class LocalClock
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tashkent");

    /// <summary>Today's date in Tashkent, which decides when a travel date has passed.</summary>
    public static DateOnly Today(TimeProvider timeProvider) =>
        DateOnly.FromDateTime(ToLocal(timeProvider.GetUtcNow()).DateTime);

    /// <summary>The moment today began in Tashkent, in UTC.</summary>
    public static DateTimeOffset StartOfToday(TimeProvider timeProvider)
    {
        var midnight = Today(timeProvider).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, Zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    public static DateTimeOffset ToLocal(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Zone);
}
