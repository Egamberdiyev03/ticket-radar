using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TicketRadar.Core.Notifications;
using TicketRadar.Worker.Bot;

namespace TicketRadar.Worker;

/// <summary>Receives Telegram updates by long polling and passes them to the dialog.</summary>
internal sealed class BotWorker(
    ITelegramBotClient client, BotDialog dialog, IBotMessenger messenger, ILogger<BotWorker> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>One user's updates run in order; different users rarely wait for each other's searches.</summary>
    private readonly SemaphoreSlim[] _userLocks = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1))];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ConnectAsync(stoppingToken);
        await client.ReceiveAsync(
            (ITelegramBotClient bot, Update update, CancellationToken ct) =>
            {
                // Not awaited, so a slow search does not hold up other users. It never throws.
                _ = HandleAsync(update, ct);
                return Task.CompletedTask;
            },
            async (_, exception, ct) =>
            {
                logger.LogWarning(exception, "Receiving updates failed, retrying");
                await Task.Delay(RetryDelay, ct);
            },
            new ReceiverOptions { AllowedUpdates = [UpdateType.Message, UpdateType.CallbackQuery] },
            stoppingToken);
    }

    private async Task ConnectAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                var me = await client.GetMe(stoppingToken);
                await client.SetMyCommands(
                    [
                        new BotCommand("search", "Chipta qidirish"),
                        new BotCommand("subscriptions", "Obunalarim"),
                        new BotCommand("cancel", "Bekor qilish"),
                    ],
                    cancellationToken: stoppingToken);
                logger.LogInformation("Bot @{Username} is running", me.Username);
                return;
            }
            catch (ApiRequestException exception) when (exception.ErrorCode is 401 or 404)
            {
                // Retrying cannot help; the exception stops the host.
                throw new InvalidOperationException("Telegram rejected the bot token. Check Telegram:BotToken.", exception);
            }
            catch (RequestException exception)
            {
                logger.LogWarning(exception, "Telegram is unreachable, retrying");
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    private async Task HandleAsync(Update update, CancellationToken cancellationToken)
    {
        if (ToInput(update) is not { } input)
        {
            return;
        }

        var userLock = _userLocks[(int)((ulong)input.TelegramUserId % (ulong)_userLocks.Length)];
        try
        {
            await userLock.WaitAsync(cancellationToken);
            try
            {
                await dialog.HandleAsync(input, cancellationToken);
            }
            finally
            {
                userLock.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (RecipientUnavailableException)
        {
            logger.LogInformation("The user blocked the bot before the reply arrived");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Handling update {UpdateId} failed", update.Id);
            await TryApologizeAsync(input.ChatId, cancellationToken);
        }
    }

    private async Task TryApologizeAsync(long chatId, CancellationToken cancellationToken)
    {
        try
        {
            await messenger.SendAsync(chatId, new BotReply("Xatolik yuz berdi. Birozdan keyin qayta urinib ko'ring."), cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "Could not report the error to the user");
        }
    }

    /// <summary>Only private chats: in a group, one person's search would be visible to and changed by others.</summary>
    private static BotInput? ToInput(Update update) => update switch
    {
        { Message: { Chat: { Type: ChatType.Private } chat, From: { } from } message } =>
            new BotInput(from.Id, chat.Id, message.Text ?? ""),
        { CallbackQuery: { Data: { } data, Message.Chat: { Type: ChatType.Private } chat } query } =>
            new BotInput(query.From.Id, chat.Id, "", new ButtonPress(query.Id, data, query.Message.Id)),
        _ => null,
    };
}
