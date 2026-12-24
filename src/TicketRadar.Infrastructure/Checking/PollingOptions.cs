using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Checking;

public sealed class PollingOptions
{
    public const string Section = "Polling";

    [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
    public TimeSpan Interval { get; set; } = TimeSpan.FromSeconds(30);

    [Range(typeof(TimeSpan), "00:00:01", "00:05:00")]
    public TimeSpan ProviderTimeout { get; set; } = TimeSpan.FromSeconds(20);

    [Range(1, 64)]
    public int MaxParallelRequests { get; set; } = 4;
}
