namespace TicketRadar.Core.Entities;

public enum NotificationState
{
    Pending,
    Sent,
}

/// <summary>
/// Remembers that a subscription was told about an offer. The row stays "open" while the offer
/// is on sale, which is what prevents repeated messages; <see cref="GoneAt"/> closes it.
/// </summary>
public class Notification
{
    public long Id { get; set; }
    public long SubscriptionId { get; set; }
    public Subscription Subscription { get; set; } = null!;

    public required string Provider { get; set; }
    public required string OfferKey { get; set; }
    public decimal Price { get; set; }

    public NotificationState State { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? GoneAt { get; set; }
}
