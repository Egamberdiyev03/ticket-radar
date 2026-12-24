using TicketRadar.Core.Entities;

namespace TicketRadar.Core.Search;

public sealed record City(string Code, string Name, string TimeZoneId, IReadOnlyList<TransportType> Transports);

/// <summary>
/// The bot's own cities and fare classes. Real providers translate these codes into their own.
/// </summary>
public static class Catalog
{
    /// <summary>Bus sources do not divide seats into classes.</summary>
    public const string StandardBusClass = "Standart";

    private const string Tashkent = "Asia/Tashkent";
    private static readonly TransportType[] All = [TransportType.Train, TransportType.Flight, TransportType.Bus];
    private static readonly TransportType[] Land = [TransportType.Train, TransportType.Bus];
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
        new("FEG", "Farg'ona", Tashkent, All),
        new("NVI", "Navoiy", Tashkent, All),
        new("JIZ", "Jizzax", Tashkent, Land),
        new("CHM", "Chim", Tashkent, [TransportType.Bus]),
        new("MOW", "Moskva", "Europe/Moscow", Air),
        new("IST", "Istanbul", "Europe/Istanbul", Air),
        new("DXB", "Dubay", "Asia/Dubai", Air),
    ];

    public static IReadOnlyList<City> CitiesFor(TransportType transport) =>
        Cities.Where(c => c.Transports.Contains(transport)).ToList();

    public static City? FindCity(string? code) => Cities.FirstOrDefault(c => c.Code == code);

    public static string CityName(string code) => FindCity(code)?.Name ?? code;

    public static IReadOnlyList<string> FareClassesFor(TransportType transport) => transport switch
    {
        TransportType.Train => ["Platskart", "Kupe", "SV"],
        TransportType.Flight => ["Ekonom", "Biznes"],
        TransportType.Bus => [StandardBusClass],
        _ => [],
    };
}
