namespace TicketRadar.Core.Entities;

public class BotUser
{
    public long Id { get; set; }
    public long TelegramUserId { get; set; }
    public long ChatId { get; set; }

    /// <summary>Name and username as Telegram last showed them; null until the user next writes to the bot.</summary>
    public string? Name { get; set; }
    public string? Username { get; set; }

    /// <summary>True once Telegram refuses delivery; cleared when the user writes to the bot again.</summary>
    public bool IsBlocked { get; set; }

    /// <summary>Set by the admin. Unlike <see cref="IsBlocked"/>, writing to the bot does not clear it.</summary>
    public bool IsBanned { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
