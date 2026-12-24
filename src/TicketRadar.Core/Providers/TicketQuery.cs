using TicketRadar.Core.Entities;

namespace TicketRadar.Core.Providers;

/// <summary>What providers are asked. Equal queries from different subscriptions share one request.</summary>
public sealed record TicketQuery(TransportType Transport, string FromCode, string ToCode, DateOnly Date);
