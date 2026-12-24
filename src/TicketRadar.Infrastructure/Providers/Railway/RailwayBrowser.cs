using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Railway;

/// <summary>
/// Fills in the search form of eticket.uzrailpass.uz as a visitor does and reads what the page itself loads.
/// The site turns away searches that do not come from its own page.
/// </summary>
public sealed class RailwayBrowser(SharedBrowser browser) : IRailwaySite, IDisposable
{
    private const string FormUrl = "https://eticket.uzrailpass.uz/uz/home";
    private const float TimeoutMs = 15_000;

    /// <summary>The calendar opens on this month and covers about half a year.</summary>
    private const int MaxMonthsAhead = 12;

    private static readonly string[] Months =
    [
        "yanvar", "fevral", "mart", "aprel", "may", "iyun", "iyul", "avgust", "sentabr", "oktabr", "noyabr", "dekabr",
    ];

    private readonly SemaphoreSlim _onePage = new(1);

    public async Task<string?> LoadTrainsAsync(
        RailwayStation from, RailwayStation to, DateOnly date, CancellationToken cancellationToken)
    {
        // The site is heavy: one page at a time keeps memory use bounded.
        await _onePage.WaitAsync(cancellationToken);
        try
        {
            return await browser.VisitAsync(page => SearchAsync(page, from, to, date), cancellationToken);
        }
        finally
        {
            _onePage.Release();
        }
    }

    public void Dispose() => _onePage.Dispose();

    private static async Task<string?> SearchAsync(IPage page, RailwayStation from, RailwayStation to, DateOnly date)
    {
        page.SetDefaultTimeout(TimeoutMs);
        IResponse trains;
        try
        {
            var document = await page.GotoAsync(FormUrl, new() { WaitUntil = WaitUntilState.Commit });
            await SharedBrowser.ThrowIfRefusedAsync(document!);

            // The first button pressed sets the departure station, the second the arrival.
            var stations = page.Locator(".popular-stations__item");
            await stations.GetByText(from.SiteName, new() { Exact = true }).ClickAsync();
            await stations.GetByText(to.SiteName, new() { Exact = true }).ClickAsync();
            if (!await PickDateAsync(page, date))
            {
                return null;
            }

            trains = await page.RunAndWaitForResponseAsync(
                () => page.Locator(".search-submit").ClickAsync(),
                response => response.Request.Method == "POST"
                    && new Uri(response.Url).AbsolutePath == "/api/v3/handbook/trains/list");
        }
        catch (TimeoutException exception)
        {
            throw new SiteRefusedException(
                $"eticket.uzrailpass.uz did not complete a search. It may have changed or be asking for a check. {exception.Message}");
        }

        await SharedBrowser.ThrowIfRefusedAsync(trains);
        ThrowIfOtherSearch(trains.Request.PostData, from, to, date);
        return await trains.TextAsync();
    }

    /// <returns>False when the calendar does not offer the date.</returns>
    private static async Task<bool> PickDateAsync(IPage page, DateOnly date)
    {
        await page.Locator(".search-field--date").First.ClickAsync();
        await page.Locator(".ngb-dp-day").First.WaitForAsync();

        // Days are labelled like "seshanba, 29-dekabr, 2026".
        var label = string.Create(CultureInfo.InvariantCulture, $", {date.Day}-{Months[date.Month - 1]}, {date.Year}");
        var day = page.Locator($".ngb-dp-day:not(.hidden)[aria-label$='{label}']");
        var next = page.Locator(".ngb-dp-arrow.right button");
        for (var month = 0; await day.CountAsync() == 0; month++)
        {
            if (await next.IsDisabledAsync())
            {
                return false;
            }

            if (month == MaxMonthsAhead)
            {
                throw new InvalidDataException($"The calendar of eticket.uzrailpass.uz has no day labelled '{label}'.");
            }

            await next.ClickAsync();
        }

        if (Regex.IsMatch(await day.GetAttributeAsync("class") ?? "", @"\bdisabled\b"))
        {
            return false;
        }

        await day.ClickAsync();
        return true;
    }

    /// <summary>Trains of another route or day must never be reported as the requested ones.</summary>
    private static void ThrowIfOtherSearch(string? sent, RailwayStation from, RailwayStation to, DateOnly date)
    {
        using var request = JsonDocument.Parse(sent ?? "{}");
        if (!(request.RootElement.TryGetProperty("directions", out var directions)
            && directions.TryGetProperty("forward", out var forward)
            && Is(forward, "depStationCode", from.SiteCode)
            && Is(forward, "arvStationCode", to.SiteCode)
            && Is(forward, "date", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))))
        {
            throw new InvalidDataException($"eticket.uzrailpass.uz searched for something else: {sent}");
        }

        static bool Is(JsonElement element, string name, string expected) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == expected;
    }
}
