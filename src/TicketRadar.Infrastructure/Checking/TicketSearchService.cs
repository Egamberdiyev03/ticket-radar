using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;

namespace TicketRadar.Infrastructure.Checking;

/// <param name="Offers">Offers on sale, or null when the provider failed.</param>
public sealed record ProviderResult(string Provider, IReadOnlyList<TicketOffer>? Offers)
{
    public bool Failed => Offers is null;
}

/// <summary>Calls providers so that a failing or hanging one never affects its neighbours.</summary>
public sealed class TicketSearchService(
    IEnumerable<ITicketProvider> providers,
    IOptions<PollingOptions> options,
    TimeProvider timeProvider,
    ILogger<TicketSearchService> logger)
{
    private readonly ITicketProvider[] _providers = [.. providers];

    public IEnumerable<ITicketProvider> ProvidersFor(TransportType transport) =>
        _providers.Where(p => p.Transport == transport);

    public async Task<IReadOnlyList<ProviderResult>> SearchAsync(TicketQuery query, CancellationToken cancellationToken) =>
        await Task.WhenAll(ProvidersFor(query.Transport).Select(p => SearchAsync(p, query, cancellationToken)));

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
            return new ProviderResult(
                provider.Name,
                [.. offers.Where(o => o.SeatsAvailable > 0 && o.Departure > now).DistinctBy(o => o.OfferKey)]);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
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
}
