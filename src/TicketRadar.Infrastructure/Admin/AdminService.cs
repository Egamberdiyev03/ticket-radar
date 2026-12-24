using Microsoft.EntityFrameworkCore;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Persistence;

namespace TicketRadar.Infrastructure.Admin;

/// <param name="Unreachable">Users who blocked the bot.</param>
public sealed record UserStats(int Total, int JoinedToday, int WithSubscriptions, int Unreachable, int Banned);

public sealed record RouteCount(TransportType Transport, string FromCode, string ToCode, int Subscriptions);

/// <summary>What the admin panel reads and changes. Callers must check that they serve the admin.</summary>
public sealed class AdminService(IDbContextFactory<TicketRadarDbContext> dbFactory, TimeProvider timeProvider)
{
    public async Task<UserStats> GetUserStatsAsync(CancellationToken cancellationToken)
    {
        var startOfToday = LocalClock.StartOfToday(timeProvider);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return new UserStats(
            await db.Users.CountAsync(cancellationToken),
            await db.Users.CountAsync(u => u.CreatedAt >= startOfToday, cancellationToken),
            await Active(db).Select(s => s.UserId).Distinct().CountAsync(cancellationToken),
            await db.Users.CountAsync(u => u.IsBlocked, cancellationToken),
            await db.Users.CountAsync(u => u.IsBanned, cancellationToken));
    }

    /// <summary>One page of users, newest first.</summary>
    public async Task<IReadOnlyList<BotUser>> GetUsersAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Users.AsNoTracking()
            .OrderByDescending(u => u.Id)
            .Skip(page * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<BotUser?> FindUserAsync(long userId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
    }

    public async Task SetBannedAsync(long userId, bool banned, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.IsBanned, banned), cancellationToken);
    }

    /// <summary>Every route with active subscriptions, the most popular first.</summary>
    public async Task<IReadOnlyList<RouteCount>> GetRoutesAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var routes = await Active(db)
            .GroupBy(s => new { s.Transport, s.FromCode, s.ToCode })
            .Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return [.. routes
            .OrderByDescending(r => r.Count).ThenBy(r => r.Key.FromCode).ThenBy(r => r.Key.ToCode)
            .Select(r => new RouteCount(r.Key.Transport, r.Key.FromCode, r.Key.ToCode, r.Count))];
    }

    private IQueryable<Subscription> Active(TicketRadarDbContext db)
    {
        var today = LocalClock.Today(timeProvider);
        return db.Subscriptions.Where(s => s.Status == SubscriptionStatus.Active && s.TravelDate >= today);
    }
}
