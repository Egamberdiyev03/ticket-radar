using System.Globalization;
using System.Text;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.Worker.Bot;

/// <summary>Turns domain objects into the Uzbek text users see.</summary>
public static class Texts
{
    /// <summary>Keeps messages readable and well below Telegram's 4096 character limit.</summary>
    private const int MaxOffersShown = 10;

    private const string SeatsUnknown =
        "ℹ️ Bu narxni Aviasales foydalanuvchilari oxirgi 48 soatda ko'rgan. Joy borligini va hozirgi narxni saytda tekshiring.";

    private static readonly NumberFormatInfo Numbers = new() { NumberGroupSeparator = " " };

    public static string Transport(TransportType transport) => transport switch
    {
        TransportType.Train => "🚆 Temir yo'l",
        TransportType.Flight => "✈️ Avia",
        TransportType.Bus => "🚌 Avtobus",
        _ => transport.ToString(),
    };

    /// <summary>What the bot waits for: the flight source knows prices, not seats.</summary>
    public static string Awaited(TransportType transport) => transport == TransportType.Flight ? "narx" : "joy";

    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Price(decimal price) => price.ToString("#,0", Numbers) + " so'm";

    public static string Route(TicketQuery query) =>
        $"{Transport(query.Transport)}: {Catalog.CityName(query.FromCode)} → {Catalog.CityName(query.ToCode)}, {Date(query.Date)}";

    public static string Filters(OfferFilter filter)
    {
        var parts = new List<string>();
        if (filter.TimeFrom is { } from && filter.TimeTo is { } to)
        {
            parts.Add($"{Time(from)}–{Time(to)}");
        }

        if (filter.FareClass is { } fareClass)
        {
            parts.Add(fareClass);
        }

        if (filter.MaxPrice is { } price)
        {
            parts.Add($"{Price(price)} gacha");
        }

        return parts.Count == 0 ? "filtrsiz" : string.Join(", ", parts);
    }

    public static string Offers(IReadOnlyList<TicketOffer> offers)
    {
        var text = new StringBuilder();
        foreach (var offer in offers.Take(MaxOffersShown))
        {
            text.AppendLine($"• {offer.Carrier} {offer.TripNumber}, {offer.FareClass}")
                .AppendLine($"  {Moment(offer.Departure)}{(offer.Arrival is { } arrival ? $" → {Moment(arrival)}" : "")}")
                .AppendLine($"  {Price(offer.Price)}{(offer.SeatsAvailable is { } seats ? $", {seats} ta joy" : "")}");
            if (offer.Url is { } url)
            {
                text.AppendLine($"  {url}");
            }
        }

        if (offers.Count > MaxOffersShown)
        {
            text.AppendLine($"… va yana {offers.Count - MaxOffersShown} ta");
        }

        if (offers.Any(o => o.SeatsAvailable is null))
        {
            text.AppendLine().AppendLine(SeatsUnknown);
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>A stored moment in Tashkent time.</summary>
    public static string LocalMoment(DateTimeOffset moment) =>
        LocalClock.ToLocal(moment).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string FullName(string? firstName, string? lastName) => $"{firstName} {lastName}".Trim();

    public static string Shorten(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        // Half of an emoji is not valid text.
        var end = char.IsHighSurrogate(text[maxLength - 2]) ? maxLength - 2 : maxLength - 1;
        return text[..end] + "…";
    }

    private static string Time(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Moment(DateTimeOffset moment) => moment.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture);
}
