namespace TicketRadar.Worker.Bot;

public sealed record Button(string Text, string Data);

/// <summary>A message text with rows of inline buttons.</summary>
public sealed record BotReply(string Text, params Button[][] Rows);

/// <summary>What the dialog needs from Telegram. Kept small so tests can replace it.</summary>
public interface IBotMessenger
{
    /// <exception cref="Core.Notifications.RecipientUnavailableException">The chat cannot be written to.</exception>
    Task SendAsync(long chatId, BotReply reply, CancellationToken cancellationToken);

    /// <summary>Replaces a message, or sends a new one when it can no longer be edited.</summary>
    Task EditAsync(long chatId, int messageId, BotReply reply, CancellationToken cancellationToken);

    /// <summary>Stops the spinner on a pressed button.</summary>
    Task AnswerButtonAsync(string callbackId, CancellationToken cancellationToken);
}
