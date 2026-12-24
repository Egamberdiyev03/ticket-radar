using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types.ReplyMarkups;
using TicketRadar.Core.Notifications;

namespace TicketRadar.Worker.Bot;

internal sealed class TelegramMessenger(ITelegramBotClient client, ILogger<TelegramMessenger> logger) : IBotMessenger
{
    public async Task SendAsync(long chatId, BotReply reply, CancellationToken cancellationToken)
    {
        try
        {
            await client.SendMessage(chatId, reply.Text, replyMarkup: Keyboard(reply), cancellationToken: cancellationToken);
        }
        catch (ApiRequestException exception) when (IsUnavailable(exception))
        {
            throw new RecipientUnavailableException(exception.Message, exception);
        }
    }

    public async Task EditAsync(long chatId, int messageId, BotReply reply, CancellationToken cancellationToken)
    {
        try
        {
            await client.EditMessageText(
                chatId, messageId, reply.Text, replyMarkup: Keyboard(reply), cancellationToken: cancellationToken);
        }
        catch (ApiRequestException exception) when (exception.Message.Contains("message is not modified"))
        {
            // The same button was pressed twice; the screen is already right.
        }
        catch (ApiRequestException exception) when (exception.ErrorCode == 400)
        {
            logger.LogDebug(exception, "Could not edit a message, sending a new one");
            await SendAsync(chatId, reply, cancellationToken);
        }
    }

    public async Task AnswerButtonAsync(string callbackId, CancellationToken cancellationToken)
    {
        try
        {
            await client.AnswerCallbackQuery(callbackId, cancellationToken: cancellationToken);
        }
        catch (RequestException exception)
        {
            // Cosmetic: Telegram rejects answers to old presses, and the press must still be handled.
            logger.LogDebug(exception, "Could not answer a button press");
        }
    }

    private static bool IsUnavailable(ApiRequestException exception) =>
        exception.ErrorCode == 403 || (exception.ErrorCode == 400 && exception.Message.Contains("chat not found"));

    private static InlineKeyboardMarkup? Keyboard(BotReply reply) =>
        reply.Rows.Length == 0
            ? null
            : new InlineKeyboardMarkup(reply.Rows.Select(
                row => row.Select(b => InlineKeyboardButton.WithCallbackData(b.Text, b.Data))));
}
