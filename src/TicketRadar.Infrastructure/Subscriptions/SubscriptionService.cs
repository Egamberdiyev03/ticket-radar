using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Persistence;

namespace TicketRadar.Infrastructure.Subscriptions;

public enum SubscribeResult
{
    Created,
    AlreadyExists,
    LimitReached,
}

public sealed class SubscriptionService(
    IDbContextFactory<TicketRadarDbContext> dbFactory,
    IOptions<SubscriptionOptions> options,
    TimeProvider timeProvider)
{
    public async Task<SubscribeResult> SubscribeAsync(long userId, SearchDraft draft, CancellationToken cancellationToken)
    {
        if (!draft.TryGetQuery(out var query))
        {
            throw new ArgumentException("The search draft is incomplete.", nameof(draft));
        }

        var active = await GetActiveAsync(userId, cancellationToken);
        if (active.Any(s => s.ToQuery() == query && s.ToFilter() == draft.ToFilter()))
        {
            return SubscribeResult.AlreadyExists;
        }

        if (active.Count >= options.Value.MaxPerUser)
        {
            return SubscribeResult.LimitReached;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.Subscriptions.Add(new Subscription
        {
            UserId = userId,
            Transport = query.Transport,
            FromCode = query.FromCode,
            ToCode = query.ToCode,
            TravelDate = query.Date,
            TimeFrom = draft.TimeFrom,
            TimeTo = draft.TimeTo,
            FareClass = draft.FareClass,
            MaxPrice = draft.MaxPrice,
            Status = SubscriptionStatus.Active,
            CreatedAt = timeProvider.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return SubscribeResult.Created;
    }

    /// <summary>Active subscriptions whose date has not passed, even if the expiry job has not run yet.</summary>
    public async Task<IReadOnlyList<Subscription>> GetActiveAsync(long userId, CancellationToken cancellationToken)
    {
        var today = LocalClock.Today(timeProvider);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Subscriptions.AsNoTracking()
            .Where(s => s.UserId == userId && s.Status == SubscriptionStatus.Active && s.TravelDate >= today)
            .OrderBy(s => s.TravelDate).ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);
    }

    /// <returns>False when the subscription is not this user's or is already closed.</returns>
    public async Task<bool> CancelAsync(long userId, long subscriptionId, CancellationToken cancellationToken) =>
        await CloseAsync(
            s => s.Id == subscriptionId && s.UserId == userId, SubscriptionStatus.Cancelled, cancellationToken) > 0;

    public Task<int> ExpirePastAsync(CancellationToken cancellationToken)
    {
        var today = LocalClock.Today(timeProvider);
        return CloseAsync(s => s.TravelDate < today, SubscriptionStatus.Expired, cancellationToken);
    }

    private async Task<int> CloseAsync(
        Expression<Func<Subscription, bool>> which,
        SubscriptionStatus status,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Subscriptions
            .Where(s => s.Status == SubscriptionStatus.Active)
            .Where(which)
            .ExecuteUpdateAsync(
                set => set.SetProperty(s => s.Status, status).SetProperty(s => s.ClosedAt, now),
                cancellationToken);
    }
}
