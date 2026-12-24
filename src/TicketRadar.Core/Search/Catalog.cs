using TicketRadar.Core.Entities;

namespace TicketRadar.Core.Search;

/// <param name="Region">Groups cities when there are too many for one screen.</param>
public sealed record City(
    string Code,
    string Name,
    string TimeZoneId,
    IReadOnlyList<TransportType> Transports,
    string? Region = null,
    bool IsOrigin = true,
    bool IsDestination = true);

/// <summary>
/// The bot's cities and fare classes. Trains and flights use the bot's own codes, which real
/// providers translate; bus stops come from <see cref="BusStops"/>.
/// </summary>
public static class Catalog
{
    /// <summary>Bus sources do not divide seats into classes.</summary>
    public const string StandardBusClass = "Standart";

    /// <summary>The flight source gives the cheapest price and does not say its class.</summary>
    public const string CheapestFlightClass = "Eng arzon tarif";

    public const string EconomyTrainClass = "Ekonom";
    public const string BusinessTrainClass = "Biznes";
    public const string VipTrainClass = "VIP";
    public const string OpenSleeperClass = "Platskart";

    private const string Tashkent = "Asia/Tashkent";
    private static readonly TransportType[] All = [TransportType.Train, TransportType.Flight];
    private static readonly TransportType[] Land = [TransportType.Train];
    private static readonly TransportType[] Air = [TransportType.Flight];

    public static IReadOnlyList<City> Cities { get; } =
    [
        new("TAS", "Toshkent", Tashkent, All),
        new("SKD", "Samarqand", Tashkent, All),
        new("BHK", "Buxoro", Tashkent, All),
        new("UGC", "Urganch", Tashkent, All),
        new("NCU", "Nukus", Tashkent, All),
        new("KSQ", "Qarshi", Tashkent, All),
        new("TMJ", "Termiz", Tashkent, All),
        new("AZN", "Andijon", Tashkent, All),
        new("NMA", "Namangan", Tashkent, All),
        new("FEG", "Farg'ona", Tashkent, Air),
        new("NVI", "Navoiy", Tashkent, All),
        new("JIZ", "Jizzax", Tashkent, Land),
        new("KHV", "Xiva", Tashkent, Land),
        new("GUL", "Guliston", Tashkent, Land),
        new("QQN", "Qo'qon", Tashkent, Land),
        new("MRG", "Marg'ilon", Tashkent, Land),
        new("POP", "Pop", Tashkent, Land),
        new("MOW", "Moskva", "Europe/Moscow", Air),
        new("IST", "Istanbul", "Europe/Istanbul", Air),
        new("DXB", "Dubay", "Asia/Dubai", Air),
        .. BusStops.All.Select(s => new City(
            s.Code, s.Name, Tashkent, [TransportType.Bus], s.Region, s.IsOrigin, s.IsDestination)),
    ];

    public static IReadOnlyList<City> CitiesFor(TransportType transport) =>
        Cities.Where(c => c.Transports.Contains(transport)).ToList();

    public static City? FindCity(string? code) => Cities.FirstOrDefault(c => c.Code == code);

    public static string CityName(string code) => FindCity(code)?.Name ?? code;

    public static IReadOnlyList<string> FareClassesFor(TransportType transport) => transport switch
    {
        TransportType.Train =>
            [EconomyTrainClass, BusinessTrainClass, VipTrainClass, "O'rindiqli", OpenSleeperClass, "Kupe", "SV"],
        TransportType.Flight => [CheapestFlightClass],
        TransportType.Bus => [StandardBusClass],
        _ => [],
    };
}
