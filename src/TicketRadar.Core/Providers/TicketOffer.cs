namespace TicketRadar.Core.Providers;

/// <param name="OfferKey">Identifies the trip and fare class within a provider. Must not depend on price or seats.</param>
/// <param name="Departure">Departure with the UTC offset of the departure city.</param>
/// <param name="Arrival">Arrival with the UTC offset of the arrival city, or null when the source does not say.</param>
/// <param name="Price">Price in UZS.</param>
/// <param name="SeatsAvailable">Zero when sold out, null when the source knows prices but not seats.</param>
/// <param name="Url">Where the user can check the offer, if the source gives a link.</param>
public sealed record TicketOffer(
    string OfferKey,
    string Carrier,
    string TripNumber,
    DateTimeOffset Departure,
    DateTimeOffset? Arrival,
    string FareClass,
    decimal Price,
    int? SeatsAvailable,
    string? Url = null);
