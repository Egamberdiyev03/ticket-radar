using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Aviasales;

public interface IAviasalesApi
{
    /// <summary>Returns the JSON with one-way prices for the day.</summary>
    /// <exception cref="SiteRefusedException">The token was rejected or there were too many requests.</exception>
    Task<string> LoadPricesAsync(TicketQuery query, CancellationToken cancellationToken);
}
