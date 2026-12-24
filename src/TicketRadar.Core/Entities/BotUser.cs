namespace TicketRadar.Core.Entities;

public class BotUser
{
    public long Id { get; set; }
    public long TelegramUserId { get; set; }
    public long ChatId { get; set; }

    /// <summary>True once Telegram refuses delivery; cleared when the user writes to the bot again.</summary>
    public bool IsBlocked { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
