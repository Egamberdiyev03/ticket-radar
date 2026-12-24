using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Providers.Aviasales;

public sealed class AviasalesOptions
{
    public const string Section = "Aviasales";

    /// <summary>API token from the Travelpayouts profile. Without it real flights are off.</summary>
    public string? Token { get; set; }

    /// <summary>How long an answer is reused. Prices are up to two days old, so asking more often gains little.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Pause between requests. The API allows 600 a minute.</summary>
    [Range(typeof(TimeSpan), "00:00:00.1", "00:01:00")]
    public TimeSpan RequestSpacing { get; set; } = TimeSpan.FromSeconds(1);
}
