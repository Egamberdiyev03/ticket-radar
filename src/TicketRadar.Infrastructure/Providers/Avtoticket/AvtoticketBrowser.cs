using System.Globalization;
using Microsoft.Playwright;
using TicketRadar.Core.Providers;

namespace TicketRadar.Infrastructure.Providers.Avtoticket;

/// <summary>
/// Visits avtoticket.uz with a real browser and reads what the page itself loads. Nothing is disguised:
/// the browser keeps its own identity, and a refusal or a check is reported, never worked around.
/// </summary>
public sealed class AvtoticketBrowser : IAvtoticketSite, IDisposable
{
    private const float TimeoutMs = 45_000;

    private readonly SemaphoreSlim _launch = new(1);
    private IPlaywright? _playwright;
    private IBrowserContext? _context;

    public async Task<string> LoadTripsAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        var context = await GetContextAsync(cancellationToken);
        var page = await context.NewPageAsync().WaitAsync(cancellationToken);
        try
        {
            return await ReadTripsAsync(page, query).WaitAsync(cancellationToken);
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    public void Dispose()
    {
        // Ends the driver process, and the browser with it.
        _playwright?.Dispose();
        _launch.Dispose();
    }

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
                    await ThrowIfRefusedAsync(document!);
                },
                response => response.Request.Method == "POST" && new Uri(response.Url).AbsolutePath == "/api/api-trips",
                new() { Timeout = TimeoutMs });
        }
        catch (TimeoutException)
        {
            throw new AvtoticketRefusedException("avtoticket.uz opened without a trip list. It may be asking for a check.");
        }

        await ThrowIfRefusedAsync(trips);
        return await trips.TextAsync();
    }

    private static async Task ThrowIfRefusedAsync(IResponse response)
    {
        if (response.Ok)
        {
            return;
        }

        var retryAfter = await response.HeaderValueAsync("retry-after");
        throw new AvtoticketRefusedException(
            $"avtoticket.uz answered {response.Status}.",
            int.TryParse(retryAfter, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                ? TimeSpan.FromSeconds(seconds)
                : null);
    }

    /// <summary>One browser stays open between checks, so the site does not send its files again each time.</summary>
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
