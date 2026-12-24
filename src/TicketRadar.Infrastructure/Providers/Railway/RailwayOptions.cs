using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Providers.Railway;

public sealed class RailwayOptions
{
    public const string Section = "Railway";

    /// <summary>Searches the site in a browser on this machine. When off, the fake train provider is used instead.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// How long an answer is reused. Polling may run far more often than the site should be asked.
    /// </summary>
    [Range(typeof(TimeSpan), "00:03:00", "01:00:00")]
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Pause between searches. The site blocks visitors after too many consecutive searches, without
    /// saying how many. Four parallel checks at this pace still fit into Polling:ProviderTimeout.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:05", "00:01:00")]
    public TimeSpan RequestSpacing { get; set; } = TimeSpan.FromSeconds(10);
}
