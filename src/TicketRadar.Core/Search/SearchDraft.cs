using System.Diagnostics.CodeAnalysis;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;

namespace TicketRadar.Core.Search;

/// <summary>The search a user is assembling step by step.</summary>
public sealed record SearchDraft
{
    public static readonly SearchDraft Empty = new();

    public TransportType? Transport { get; init; }
    public string? FromCode { get; init; }
    public string? ToCode { get; init; }
    public DateOnly? Date { get; init; }
    public TimeOnly? TimeFrom { get; init; }
    public TimeOnly? TimeTo { get; init; }
    public string? FareClass { get; init; }
    public decimal? MaxPrice { get; init; }

    public bool TryGetQuery([NotNullWhen(true)] out TicketQuery? query)
    {
        query = Transport is { } transport && FromCode is { } from && ToCode is { } to && Date is { } date
            ? new TicketQuery(transport, from, to, date)
            : null;
        return query is not null;
    }

    public OfferFilter ToFilter() => new(TimeFrom, TimeTo, FareClass, MaxPrice);
}
