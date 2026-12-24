using System.Globalization;
using Microsoft.Playwright;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

/// <summary>Opens the trip page of avtoticket.uz and reads what the page itself loads.</summary>
public sealed class AvtoticketBrowser(SharedBrowser browser) : IAvtoticketSite
{
    private const float TimeoutMs = 45_000;

    public Task<string> LoadTripsAsync(TicketQuery query, CancellationToken cancellationToken) =>
        browser.VisitAsync(page => ReadTripsAsync(page, query), cancellationToken);

    private static async Task<string> ReadTripsAsync(IPage page, TicketQuery query)
    {
        var date = query.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var url = $"https://avtoticket.uz/trips/{Uri.EscapeDataString(query.FromCode)}/{Uri.EscapeDataString(query.ToCode)}/{date}";

        IResponse trips;
        try
        {
            trips = await page.RunAndWaitForResponseAsync(
                async () =>
                {
                    var document = await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.Commit, Timeout = TimeoutMs });
                    await SharedBrowser.ThrowIfRefusedAsync(document!);
                },
                response => response.Request.Method == "POST" && new Uri(response.Url).AbsolutePath == "/api/api-trips",
                new() { Timeout = TimeoutMs });
        }
        catch (TimeoutException)
        {
            throw new SiteRefusedException("avtoticket.uz opened without a trip list. It may be asking for a check.");
        }

        await SharedBrowser.ThrowIfRefusedAsync(trips);
        return await trips.TextAsync();
    }
}
