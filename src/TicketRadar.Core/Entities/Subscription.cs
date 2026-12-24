using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.Core.Entities;

public enum SubscriptionStatus
{
    Active,
    Cancelled,
    Expired,
}

public class Subscription
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public BotUser User { get; set; } = null!;

    public TransportType Transport { get; set; }
    public required string FromCode { get; set; }
    public required string ToCode { get; set; }
    public DateOnly TravelDate { get; set; }

    public TimeOnly? TimeFrom { get; set; }
    public TimeOnly? TimeTo { get; set; }
    public string? FareClass { get; set; }
    public decimal? MaxPrice { get; set; }

    public SubscriptionStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }

    public TicketQuery ToQuery() => new(Transport, FromCode, ToCode, TravelDate);

    public OfferFilter ToFilter() => new(TimeFrom, TimeTo, FareClass, MaxPrice);
}
