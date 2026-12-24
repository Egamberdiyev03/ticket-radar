namespace TicketRadar.Infrastructure.Providers.Railway;

/// <param name="CityCode">The bot's own code, from the catalog.</param>
/// <param name="SiteCode">The site's station code.</param>
/// <param name="SiteName">The station's button on the Uzbek search form.</param>
public sealed record RailwayStation(string CityCode, string SiteCode, string SiteName)
{
    /// <summary>The stations with a button on the search form of eticket.uzrailpass.uz on 2026-12-24.</summary>
    public static IReadOnlyList<RailwayStation> All { get; } =
    [
        new("TAS", "2900000", "Toshkent"),
        new("SKD", "2900700", "Samarqand"),
        new("BHK", "2900800", "Buxoro"),
        new("KHV", "2900172", "Xiva"),
        new("UGC", "2900790", "Urganch"),
        new("NCU", "2900970", "Nukus"),
        new("NVI", "2900930", "Navoiy"),
        new("AZN", "2900680", "Andijon"),
        new("KSQ", "2900750", "Qarshi"),
        new("JIZ", "2900720", "Jizzax"),
        new("TMJ", "2900255", "Termiz"),
        new("GUL", "2900850", "Guliston"),
        new("QQN", "2900880", "Qo'qon"),
        new("MRG", "2900920", "Marg'ilon"),
        new("POP", "2900693", "Pop"),
        new("NMA", "2900940", "Namangan"),
    ];

    public static RailwayStation? Find(string cityCode) => All.FirstOrDefault(s => s.CityCode == cityCode);
}
