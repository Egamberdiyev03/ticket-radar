using TicketRadar.Core.Providers;

namespace TicketRadar.Core.Search;

/// <summary>Optional limits; null means "any". All bounds are inclusive.</summary>
public sealed record OfferFilter(TimeOnly? TimeFrom, TimeOnly? TimeTo, string? FareClass, decimal? MaxPrice)
{
    public bool Matches(TicketOffer offer)
    {
        // Compare whole minutes, so a trip at 12:00:30 still counts as 12:00.
        var local = offer.Departure;
        var time = new TimeOnly(local.Hour, local.Minute);

        return offer.SeatsAvailable is null or > 0
            && (TimeFrom is null || time >= TimeFrom)
            && (TimeTo is null || time <= TimeTo)
            && (FareClass is null || string.Equals(FareClass, offer.FareClass, StringComparison.OrdinalIgnoreCase))
            && (MaxPrice is null || offer.Price <= MaxPrice);
    }
}
