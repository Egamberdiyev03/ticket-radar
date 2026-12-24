using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using TicketRadar.Core.Entities;
using TicketRadar.Infrastructure.Persistence;

namespace TicketRadar.Infrastructure.Admin;

/// <summary>Stores broadcasts and their progress, so that a restart neither loses nor repeats one.</summary>
public sealed class BroadcastService(IDbContextFactory<TicketRadarDbContext> dbFactory, TimeProvider timeProvider)
{
    private readonly Channel<bool> _started = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Saves a draft in place of the previous one, whose buttons then stop working.</summary>
    public async Task<long> CreateDraftAsync(string text, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Broadcasts.Where(b => b.StartedAt == null).ExecuteDeleteAsync(cancellationToken);
        var broadcast = new Broadcast { Text = text, CreatedAt = timeProvider.GetUtcNow() };
        db.Broadcasts.Add(broadcast);
        await db.SaveChangesAsync(cancellationToken);
        return broadcast.Id;
    }

    /// <returns>False when the draft is gone or was already started, for example by a double tap.</returns>
    public async Task<bool> StartAsync(long id, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var started = await db.Broadcasts.Where(b => b.Id == id && b.StartedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.StartedAt, now), cancellationToken) > 0;
        if (started)
        {
            _started.Writer.TryWrite(true);
        }

        return started;
    }

    public async Task WaitForStartAsync(CancellationToken cancellationToken) =>
        await _started.Reader.ReadAsync(cancellationToken);

    public async Task<Broadcast?> NextUnfinishedAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.Broadcasts.AsNoTracking()
            .Where(b => b.StartedAt != null && b.FinishedAt == null)
            .OrderBy(b => b.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int> CountRecipientsAsync(long? adminTelegramId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Recipients(db, adminTelegramId).CountAsync(cancellationToken);
    }

    public async Task<BotUser?> NextRecipientAsync(
        Broadcast broadcast, long? adminTelegramId, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await Recipients(db, adminTelegramId).AsNoTracking()
            .Where(u => u.Id > broadcast.LastUserId)
            .OrderBy(u => u.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Not cancellable: a message that went out must be recorded even during shutdown.</summary>
    public async Task SaveProgressAsync(Broadcast broadcast)
    {
        await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
        db.Broadcasts.Update(broadcast);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    public async Task MarkUnreachableAsync(long userId)
    {
        await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
        await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.IsBlocked, true), CancellationToken.None);
    }

    /// <summary>The admin wrote the message and gets a report instead.</summary>
    private static IQueryable<BotUser> Recipients(TicketRadarDbContext db, long? adminTelegramId) =>
        db.Users.Where(u => !u.IsBlocked && !u.IsBanned && u.TelegramUserId != adminTelegramId);
}
