using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;

namespace TicketRadar.Infrastructure.Checking;

/// <param name="Offers">Offers on sale, or null when the provider failed.</param>
public sealed record ProviderResult(string Provider, IReadOnlyList<TicketOffer>? Offers)
{
    public bool Failed => Offers is null;
}

/// <summary>How a source has answered since startup.</summary>
/// <param name="FailuresInARow">Zero when the last answer was good.</param>
public sealed record ProviderStatus(
    string Provider,
    TransportType Transport,
    DateTimeOffset? LastSuccess = null,
    DateTimeOffset? LastFailure = null,
    string? LastError = null,
    int FailuresInARow = 0);

/// <summary>Calls providers so that a failing or hanging one never affects its neighbours.</summary>
public sealed class TicketSearchService(
    IEnumerable<ITicketProvider> providers,
    IOptions<PollingOptions> options,
    TimeProvider timeProvider,
    ILogger<TicketSearchService> logger)
{
    private readonly ITicketProvider[] _providers = [.. providers];
    private readonly ConcurrentDictionary<string, ProviderStatus> _statuses = [];

    public IReadOnlyList<ProviderStatus> Statuses => [.. _providers.Select(StatusOf)];

    public IEnumerable<ITicketProvider> ProvidersFor(TicketQuery query) => _providers.Where(
        p => p.Transport == query.Transport && p.Serves(query.FromCode) && p.Serves(query.ToCode));

    public IReadOnlyList<City> CitiesFor(TransportType transport) =>
        [.. Catalog.CitiesFor(transport).Where(c => _providers.Any(p => p.Transport == transport && p.Serves(c.Code)))];

    public async Task<IReadOnlyList<ProviderResult>> SearchAsync(TicketQuery query, CancellationToken cancellationToken) =>
        await Task.WhenAll(ProvidersFor(query).Select(p => SearchAsync(p, query, cancellationToken)));

    public async Task<ProviderResult> SearchAsync(
        ITicketProvider provider, TicketQuery query, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(options.Value.ProviderTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            // WaitAsync also covers providers that ignore the cancellation token.
            var offers = await provider.SearchAsync(query, linked.Token).WaitAsync(linked.Token);
            var now = timeProvider.GetUtcNow();
            Record(provider, s => s with { LastSuccess = now, FailuresInARow = 0 });
            return new ProviderResult(
                provider.Name,
                [.. offers.Where(o => o.SeatsAvailable is null or > 0 && o.Departure > now).DistinctBy(o => o.OfferKey)]);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            var error = timeout.IsCancellationRequested ? "Timeout" : exception.Message;
            Record(provider, s => s with
            {
                LastFailure = timeProvider.GetUtcNow(), LastError = error, FailuresInARow = s.FailuresInARow + 1,
            });

            if (timeout.IsCancellationRequested)
            {
                logger.LogWarning("Provider {Provider} timed out for {Query}", provider.Name, query);
            }
            else
            {
                logger.LogError(exception, "Provider {Provider} failed for {Query}", provider.Name, query);
            }

            return new ProviderResult(provider.Name, null);
        }
    }

    private ProviderStatus StatusOf(ITicketProvider provider) =>
        _statuses.GetValueOrDefault(provider.Name) ?? new ProviderStatus(provider.Name, provider.Transport);

    private void Record(ITicketProvider provider, Func<ProviderStatus, ProviderStatus> change) =>
        _statuses.AddOrUpdate(
            provider.Name,
            _ => change(new ProviderStatus(provider.Name, provider.Transport)),
            (_, status) => change(status));
}
