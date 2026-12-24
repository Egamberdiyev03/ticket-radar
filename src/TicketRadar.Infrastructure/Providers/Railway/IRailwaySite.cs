using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Railway;

public interface IRailwaySite
{
    /// <summary>
    /// Searches with the site's own form and returns the JSON the page received for its train list,
    /// or null when the form does not offer the date yet.
    /// </summary>
    /// <exception cref="SiteRefusedException">The site turned the search away or asked for a check.</exception>
    Task<string?> LoadTrainsAsync(RailwayStation from, RailwayStation to, DateOnly date, CancellationToken cancellationToken);
}
