using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Checking;

public sealed class PollingOptions
{
    public const string Section = "Polling";

    [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(30);

    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan ProviderTimeout { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a source may keep failing before subscribers are told it is not being checked.</summary>
    [Range(typeof(TimeSpan), "00:01:00", "1.00:00:00")]
    public TimeSpan OutageNotice { get; set; } = TimeSpan.FromMinutes(30);

    [Range(1, 64)]
    public int MaxParallelRequests { get; set; } = 4;
}
