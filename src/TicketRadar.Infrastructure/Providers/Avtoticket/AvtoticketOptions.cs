using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

public sealed class AvtoticketOptions
{
    public const string Section = "Avtoticket";

    /// <summary>Bearer token, a secret. Without it the fake bus provider is used instead.</summary>
    public string Token { get; set; } = "";

    /// <summary>
    /// How long an answer is reused. Polling may run far more often than the site should be asked.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:30", "01:00:00")]
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Pause between requests. The site reports a limit of 30 without its period;
    /// the default assumes a minute and stays below it.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:01:00")]
    public TimeSpan RequestSpacing { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>The bot's city codes mapped to the site's stop ids. Only these cities are offered for buses.</summary>
    public Dictionary<string, string> Stations { get; set; } = [];
}
