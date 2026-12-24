using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Subscriptions;

public sealed class SubscriptionOptions
{
    public const string Section = "Subscriptions";

    /// <summary>The upper bound keeps the subscription list within one Telegram message.</summary>
    [Range(1, 30)]
    public int MaxPerUser { get; set; } = 10;
}
