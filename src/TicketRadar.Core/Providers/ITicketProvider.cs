using TicketRadar.Core.Entities;

namespace TicketRadar.Core.Providers;

/// <summary>A ticket source. Register an implementation in DI to connect it.</summary>
public interface ITicketProvider
{
    /// <summary>Stable unique name. It is stored with notifications, so do not rename it casually.</summary>
    string Name { get; }

    TransportType Transport { get; }

    /// <summary>Whether the source knows this city. Users are only offered cities some provider serves.</summary>
    bool Serves(string cityCode) => true;

    /// <summary>
    /// Returns every offer for the query, unfiltered. Throw on failure: an empty list means
    /// "nothing on sale" and would make known offers look sold out.
    /// </summary>
    Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken);
}
