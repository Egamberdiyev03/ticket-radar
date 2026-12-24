using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

public interface IAvtoticketSite
{
    /// <summary>Opens the trip page and returns the JSON the page received for its trip list.</summary>
    /// <exception cref="SiteRefusedException">The site turned the visit away or asked for a check.</exception>
    Task<string> LoadTripsAsync(TicketQuery query, CancellationToken cancellationToken);
}
