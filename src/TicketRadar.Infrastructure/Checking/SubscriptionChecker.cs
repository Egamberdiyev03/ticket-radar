using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Notifications;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Persistence;
using TicketRadar.Infrastructure.Subscriptions;

namespace TicketRadar.Infrastructure.Checking;

public sealed record CycleReport(DateTimeOffset FinishedAt, int Subscriptions, int Queries);

/// <summary>One polling cycle: expire, query providers once per distinct query, notify about new offers.</summary>
public sealed class SubscriptionChecker(
    IDbContextFactory<TicketRadarDbContext> dbFactory,
    SubscriptionService subscriptionService,
    TicketSearchService searchService,
    IOfferNotifier notifier,
    IOptions<PollingOptions> options,
    TimeProvider timeProvider,
    ILogger<SubscriptionChecker> logger)
{
    /// <summary>Queries whose source keeps failing. Cycles never overlap, so no locking is needed.</summary>
    private readonly Dictionary<(TicketQuery Query, string Provider), Outage> _outages = [];

    /// <summary>The last cycle that ran to the end, or null when none has since startup.</summary>
    public CycleReport? LastCycle { get; private set; }

    public async Task RunCycleAsync(CancellationToken cancellationToken)
    {
        var expired = await subscriptionService.ExpirePastAsync(cancellationToken);
        var groups = SubscriptionGrouping.ByQuery(await LoadActiveAsync(cancellationToken));
        var results = await SearchAllAsync(groups.Keys, cancellationToken);

        foreach (var (query, subscriptions) in groups)
        {
            foreach (var subscription in subscriptions)
            {
                try
                {
                    await ProcessAsync(subscription, [.. results[query]], cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "Processing subscription {SubscriptionId} failed", subscription.Id);
                }
            }

            await ReportOutagesAsync(query, subscriptions, results[query], cancellationToken);
        }

        foreach (var ended in _outages.Keys.Where(k => !groups.ContainsKey(k.Query)).ToList())
        {
            _outages.Remove(ended);
        }

        var cycle = new CycleReport(timeProvider.GetUtcNow(), groups.Sum(g => g.Value.Count), groups.Count);
        LastCycle = cycle;
        logger.LogInformation(
            "Cycle finished: {Expired} expired, {Subscriptions} subscriptions checked with {Queries} queries",
            expired, cycle.Subscriptions, cycle.Queries);
    }

    private async Task<List<Subscription>> LoadActiveAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Subscriptions.AsNoTracking()
            .Include(s => s.User)
            .Where(s => s.Status == SubscriptionStatus.Active && !s.User.IsBlocked && !s.User.IsBanned)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    private async Task<IReadOnlyDictionary<TicketQuery, ConcurrentBag<ProviderResult>>> SearchAllAsync(
        IEnumerable<TicketQuery> queries, CancellationToken cancellationToken)
    {
        var results = queries.ToDictionary(q => q, _ => new ConcurrentBag<ProviderResult>());
        var requests = results.Keys.SelectMany(searchService.ProvidersFor, (q, p) => (Query: q, Provider: p));
        var parallel = new ParallelOptions
        {
            MaxDegreeOfParallelism = options.Value.MaxParallelRequests,
            CancellationToken = cancellationToken,
        };

        await Parallel.ForEachAsync(requests, parallel, async (request, ct) =>
            results[request.Query].Add(await searchService.SearchAsync(request.Provider, request.Query, ct)));
        return results;
    }

    private async Task ProcessAsync(
        Subscription subscription, IReadOnlyList<ProviderResult> results, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var open = await db.Notifications
            .Where(n => n.SubscriptionId == subscription.Id && n.GoneAt == null)
            .ToDictionaryAsync(n => (n.Provider, n.OfferKey), cancellationToken);

        var filter = subscription.ToFilter();
        var toSend = new List<(TicketOffer Offer, Notification Notification)>();

        // Failed providers are skipped entirely: their offers are unknown, not sold out.
        foreach (var result in results.Where(r => !r.Failed))
        {
            var onSale = result.Offers!.Select(o => o.OfferKey).ToHashSet();
            foreach (var gone in open.Values.Where(n => n.Provider == result.Provider && !onSale.Contains(n.OfferKey)))
            {
                if (gone.State == NotificationState.Pending)
                {
                    db.Notifications.Remove(gone);
                }
                else
                {
                    gone.GoneAt = timeProvider.GetUtcNow();
                }
            }

            foreach (var offer in result.Offers!.Where(filter.Matches))
            {
                if (!open.TryGetValue((result.Provider, offer.OfferKey), out var notification))
                {
                    notification = new Notification
                    {
                        SubscriptionId = subscription.Id,
                        Provider = result.Provider,
                        OfferKey = offer.OfferKey,
                        CreatedAt = timeProvider.GetUtcNow(),
                    };
                    db.Notifications.Add(notification);
                }

                if (notification.State == NotificationState.Pending)
                {
                    notification.Price = offer.Price;
                    toSend.Add((offer, notification));
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        if (toSend.Count == 0 || !await IsStillActiveAsync(db, subscription.Id, cancellationToken))
        {
            return;
        }

        try
        {
            await notifier.NotifyAsync(
                subscription, [.. toSend.Select(t => t.Offer).OrderBy(o => o.Departure).ThenBy(o => o.Price)], cancellationToken);
        }
        catch (RecipientUnavailableException)
        {
            logger.LogInformation("User {UserId} is unreachable, pausing their subscriptions", subscription.UserId);
            await db.Users.Where(u => u.Id == subscription.UserId)
                .ExecuteUpdateAsync(set => set.SetProperty(u => u.IsBlocked, true), cancellationToken);
            return;
        }

        foreach (var (_, notification) in toSend)
        {
            notification.State = NotificationState.Sent;
            notification.SentAt = timeProvider.GetUtcNow();
        }

        // The message is out; record it even during shutdown, or it would be sent again.
        await db.SaveChangesAsync(CancellationToken.None);
    }

    /// <summary>Silence means "no seats", so subscribers are told once when a source stays down, and once when it is back.</summary>
    private async Task ReportOutagesAsync(
        TicketQuery query, IEnumerable<Subscription> subscriptions, IEnumerable<ProviderResult> results, CancellationToken cancellationToken)
    {
        foreach (var result in results)
        {
            var key = (query, result.Provider);
            if (!result.Failed)
            {
                if (_outages.Remove(key, out var ended) && ended.Announced)
                {
                    await AnnounceAsync(recovered: true);
                }

                continue;
            }

            if (!_outages.TryGetValue(key, out var outage))
            {
                _outages[key] = outage = new Outage(timeProvider.GetUtcNow());
            }

            if (!outage.Announced && timeProvider.GetUtcNow() - outage.Since >= options.Value.OutageNotice)
            {
                _outages[key] = outage with { Announced = true };
                await AnnounceAsync(recovered: false);
            }
        }

        async Task AnnounceAsync(bool recovered)
        {
            foreach (var subscription in subscriptions.DistinctBy(s => s.UserId))
            {
                try
                {
                    await notifier.NotifyOutageAsync(subscription, recovered, cancellationToken);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(exception, "Could not tell user {UserId} about an outage", subscription.UserId);
                }
            }
        }
    }

    private sealed record Outage(DateTimeOffset Since, bool Announced = false);

    /// <summary>The user may have cancelled, blocked the bot or been banned while providers were being queried.</summary>
    private static Task<bool> IsStillActiveAsync(TicketRadarDbContext db, long subscriptionId, CancellationToken cancellationToken) =>
        db.Subscriptions.AnyAsync(
            s => s.Id == subscriptionId && s.Status == SubscriptionStatus.Active && !s.User.IsBlocked && !s.User.IsBanned,
            cancellationToken);
}
