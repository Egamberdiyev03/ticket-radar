using TicketRadar.Core.Providers;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

public interface IAvtoticketSite
{
    /// <summary>Opens the trip page and returns the JSON the page received for its trip list.</summary>
    /// <exception cref="AvtoticketRefusedException">The site turned the visit away or asked for a check.</exception>
    Task<string> LoadTripsAsync(TicketQuery query, CancellationToken cancellationToken);
}

public sealed class AvtoticketRefusedException(string message, TimeSpan? retryAfter = null) : Exception(message)
{
    /// <summary>How long the site asked to wait, if it said so.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
