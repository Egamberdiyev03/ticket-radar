using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Subscriptions;

public sealed class SubscriptionOptions
{
    public const string Section = "Subscriptions";

    [Range(1, 100)]
    public int MaxPerUser { get; set; } = 10;
}
