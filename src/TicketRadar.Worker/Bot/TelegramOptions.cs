using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Worker.Bot;

public sealed class TelegramOptions
{
    public const string Section = "Telegram";

    [Required(ErrorMessage =
        "Telegram:BotToken is not set. Use user-secrets or the Telegram__BotToken environment variable.")]
    public string BotToken { get; set; } = "";
}
