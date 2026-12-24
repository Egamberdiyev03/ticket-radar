using Microsoft.EntityFrameworkCore;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Persistence;

namespace TicketRadar.Worker.Bot;

/// <summary>Loads and saves users with their half-finished searches.</summary>
public sealed class DialogStore(IDbContextFactory<TicketRadarDbContext> dbFactory, TimeProvider timeProvider)
{
    /// <summary>Hearing from a user also proves they have not blocked the bot.</summary>
    public async Task<DialogState> LoadAsync(BotInput input, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.Users.SingleOrDefaultAsync(u => u.TelegramUserId == input.TelegramUserId, cancellationToken);
        if (user is null)
        {
            user = new BotUser { TelegramUserId = input.TelegramUserId, CreatedAt = timeProvider.GetUtcNow() };
            db.Users.Add(user);
        }

        user.ChatId = input.ChatId;
        user.Name = input.Name;
        user.Username = input.Username;
        user.IsBlocked = false;
        await db.SaveChangesAsync(cancellationToken);

        var state = await db.DialogStates.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == user.Id, cancellationToken)
            ?? new DialogState { UserId = user.Id };
        state.User = user;
        return state;
    }

    public async Task SaveAsync(long userId, DialogStep step, SearchDraft draft, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var state = await db.DialogStates.SingleOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (state is null)
        {
            state = new DialogState { UserId = userId };
            db.DialogStates.Add(state);
        }

        state.Step = step;
        state.Draft = draft;
        state.UpdatedAt = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }
}
