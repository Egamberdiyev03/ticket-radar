using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

public sealed class AvtoticketOptions
{
    public const string Section = "Avtoticket";

    /// <summary>Opens the site in a browser on this machine. When off, the fake bus provider is used instead.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// How long an answer is reused. Polling may run far more often than the site should be asked.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:30", "01:00:00")]
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Pause between page loads. The site reports a limit of 30 requests without its period;
    /// a page makes two of them, so the default stays below the limit if the period is a minute.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:01:00")]
    public TimeSpan RequestSpacing { get; set; } = TimeSpan.FromSeconds(5);
}
