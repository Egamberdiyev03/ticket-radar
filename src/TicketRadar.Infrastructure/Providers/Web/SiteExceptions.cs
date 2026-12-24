namespace TicketRadar.Infrastructure.Providers.Web;

/// <summary>The site turned the visit away or asked for a check. Visits stop for a while.</summary>
public sealed class SiteRefusedException(string message, TimeSpan? retryAfter = null) : Exception(message)
{
    /// <summary>How long the site asked to wait, if it said so.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
