using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Notifications;
using TicketRadar.Infrastructure.Admin;

namespace TicketRadar.Worker.Bot;

/// <summary>Delivers started broadcasts to one user after another and reports to the admin.</summary>
public sealed class BroadcastSender(
    BroadcastService broadcasts,
    IBotMessenger messenger,
    IOptions<TelegramOptions> options,
    TimeProvider timeProvider,
    ILogger<BroadcastSender> logger)
{
    /// <summary>Telegram allows about 30 messages a second; ticket notifications need room too.</summary>
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private const int Attempts = 3;

    public async Task SendPendingAsync(CancellationToken cancellationToken)
    {
        while (await broadcasts.NextUnfinishedAsync(cancellationToken) is { } broadcast)
        {
            while (await broadcasts.NextRecipientAsync(broadcast, options.Value.AdminChatId, cancellationToken) is { } user)
            {
                if (await TrySendAsync(user, broadcast.Text, cancellationToken))
                {
                    broadcast.Delivered++;
                }
                else
                {
                    broadcast.Failed++;
                }

                broadcast.LastUserId = user.Id;
                await broadcasts.SaveProgressAsync(broadcast);
                await Task.Delay(Spacing, timeProvider, cancellationToken);
            }

            broadcast.FinishedAt = timeProvider.GetUtcNow();
            await broadcasts.SaveProgressAsync(broadcast);
            await ReportAsync(broadcast, cancellationToken);
        }
    }

    private async Task<bool> TrySendAsync(BotUser user, string text, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await messenger.SendAsync(user.ChatId, new BotReply(text), cancellationToken);
                return true;
            }
            catch (RecipientUnavailableException)
            {
                await broadcasts.MarkUnreachableAsync(user.Id);
                return false;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Broadcast to user {UserId} failed, attempt {Attempt}", user.Id, attempt);
                if (attempt == Attempts)
                {
                    return false;
                }

                await Task.Delay(RetryDelay, timeProvider, cancellationToken);
            }
        }
    }

    private async Task ReportAsync(Broadcast broadcast, CancellationToken cancellationToken)
    {
        if (options.Value.AdminChatId is not { } admin)
        {
            return;
        }

        try
        {
            var failed = broadcast.Failed > 0 ? $"\nYetib bormadi: {broadcast.Failed}" : "";
            await messenger.SendAsync(
                admin, new BotReply($"📢 Xabar yuborib bo'lindi.\nYetib bordi: {broadcast.Delivered}{failed}"), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not report a broadcast to the admin");
        }
    }
}
