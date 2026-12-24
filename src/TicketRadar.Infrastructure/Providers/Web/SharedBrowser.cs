using System.Globalization;
using Microsoft.Playwright;

namespace TicketRadar.Infrastructure.Providers.Web;

/// <summary>
/// The one browser all sites are visited with: a second one would not fit a small server. Nothing is
/// disguised: the browser keeps its own identity, and a refusal or a check is reported, never worked around.
/// </summary>
public sealed class SharedBrowser : IDisposable
{
    private readonly SemaphoreSlim _launch = new(1);
    private IPlaywright? _playwright;
    private IBrowserContext? _context;

    /// <summary>Opens a page for one visit and closes it afterwards, also when the visit is cancelled.</summary>
    public async Task<T> VisitAsync<T>(Func<IPage, Task<T>> visit, CancellationToken cancellationToken)
    {
        var context = await GetContextAsync(cancellationToken);
        var page = await context.NewPageAsync().WaitAsync(cancellationToken);
        try
        {
            return await visit(page).WaitAsync(cancellationToken);
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    /// <exception cref="SiteRefusedException">The response is not a success.</exception>
    public static async Task ThrowIfRefusedAsync(IResponse response)
    {
        if (response.Ok)
        {
            return;
        }

        var retryAfter = await response.HeaderValueAsync("retry-after");
        throw new SiteRefusedException(
            $"{new Uri(response.Url).Host} answered {response.Status}.",
            int.TryParse(retryAfter, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                ? TimeSpan.FromSeconds(seconds)
                : null);
    }

    public void Dispose()
    {
        // Ends the driver process, and the browser with it.
        _playwright?.Dispose();
        _launch.Dispose();
    }

    /// <summary>The browser stays open between checks, so sites do not send their files again each time.</summary>
    private async Task<IBrowserContext> GetContextAsync(CancellationToken cancellationToken)
    {
        await _launch.WaitAsync(cancellationToken);
        try
        {
            if (_context?.Browser is { IsConnected: true })
            {
                return _context;
            }

            _playwright ??= await Playwright.CreateAsync();
            var browser = await _playwright.Chromium.LaunchAsync();
            return _context = await browser.NewContextAsync(new() { Locale = "uz-UZ", TimezoneId = "Asia/Tashkent" });
        }
        finally
        {
            _launch.Release();
        }
    }
}
