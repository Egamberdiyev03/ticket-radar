using System.ComponentModel.DataAnnotations;

namespace TicketRadar.Infrastructure.Providers.Fake;

public sealed class FakeProviderOptions
{
    public const string Section = "FakeProviders";

    /// <summary>How often invented seats appear and sell out.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
    public TimeSpan ChangeInterval { get; set; } = TimeSpan.FromMinutes(10);
}
