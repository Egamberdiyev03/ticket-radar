using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;

namespace TicketRadar.Core.Search;

public static class SubscriptionGrouping
{
    /// <summary>One entry per distinct query; filters differ inside a group and are applied afterwards.</summary>
    public static IReadOnlyDictionary<TicketQuery, IReadOnlyList<Subscription>> ByQuery(
        IEnumerable<Subscription> subscriptions) =>
        subscriptions
            .GroupBy(s => s.ToQuery())
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Subscription>)g.ToList());
}
