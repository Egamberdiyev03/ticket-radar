using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using TicketRadar.Infrastructure.Persistence;
using TicketRadar.Worker.Bot;

namespace TicketRadar.Worker;

/// <summary>
/// Asks Telegram once per start for the names of users who joined before names were stored.
/// Everyone else's name is saved whenever they write to the bot.
/// </summary>
internal sealed class UserNameWorker(
    ITelegramBotClient client,
    IDbContextFactory<TicketRadarDbContext> dbFactory,
    TimeProvider timeProvider,
    ILogger<UserNameWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(100);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await FillAsync(stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            // Names are a convenience: the rest is tried again at the next start.
            logger.LogWarning(exception, "Loading user names stopped early");
        }
    }

    private async Task FillAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var nameless = await db.Users.Where(u => u.Name == null)
            .Select(u => new { u.Id, u.ChatId })
            .ToListAsync(cancellationToken);

        foreach (var user in nameless)
        {
            try
            {
                var chat = await client.GetChat(user.ChatId, cancellationToken);
                var name = Texts.FullName(chat.FirstName, chat.LastName);

                // The user may have written meanwhile; what they sent then is at least as fresh.
                await db.Users.Where(u => u.Id == user.Id && u.Name == null).ExecuteUpdateAsync(
                    set => set.SetProperty(u => u.Name, name).SetProperty(u => u.Username, chat.Username), cancellationToken);
            }
            catch (ApiRequestException exception)
            {
                logger.LogInformation("Telegram does not tell the name of user {UserId}: {Reason}", user.Id, exception.Message);
            }

            await Task.Delay(Spacing, timeProvider, cancellationToken);
        }
    }
}
