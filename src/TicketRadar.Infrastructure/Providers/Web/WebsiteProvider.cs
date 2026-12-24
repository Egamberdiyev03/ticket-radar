using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;

namespace TicketRadar.Infrastructure.Providers.Web;

/// <summary>
/// A source read from a website's own pages or its public API. Polling may run far more often than a site should be
/// visited, so answers are reused, visits are spaced out, and a refusal pauses them.
/// </summary>
/// <param name="cacheDuration">How long an answer is reused.</param>
/// <param name="requestSpacing">Pause between visits.</param>
public abstract class WebsiteProvider(TimeSpan cacheDuration, TimeSpan requestSpacing, TimeProvider timeProvider) : ITicketProvider
{
    private static readonly TimeSpan FirstPause = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestPause = TimeSpan.FromHours(1);
    private static readonly TimeSpan TashkentOffset = TimeSpan.FromHours(5);

    private readonly ConcurrentDictionary<TicketQuery, (DateTimeOffset ExpiresAt, IReadOnlyList<TicketOffer> Offers)> _cache = [];
    private readonly ConcurrentDictionary<TicketQuery, DateTimeOffset> _unreadableUntil = [];
    private readonly SemaphoreSlim _gate = new(1);
    private DateTimeOffset _nextRequestAt;
    private DateTimeOffset _pausedUntil;
    private int _refusals;

    public abstract string Name { get; }
    public abstract TransportType Transport { get; }

    /// <summary>The site's address, for error messages.</summary>
    protected abstract string Site { get; }

    public abstract bool Serves(string cityCode);

    public async Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        if (FromCache(query) is { } cached)
        {
            return cached;
        }

        if (_unreadableUntil.TryGetValue(query, out var until))
        {
            if (until > timeProvider.GetUtcNow())
            {
                throw new InvalidDataException($"{Site} sent an unreadable answer; next visit after {until:u}.");
            }

            _unreadableUntil.TryRemove(query, out _);
        }

        await WaitForTurnAsync(cancellationToken);
        if (FromCache(query) is { } justLoaded)
        {
            return justLoaded;
        }

        var offers = await ReadAsync(query, cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var expired in _cache.Where(e => e.Value.ExpiresAt <= now))
        {
            _cache.TryRemove(expired);
        }

        _cache[query] = (now + cacheDuration, offers);
        return offers;
    }

    private IReadOnlyList<TicketOffer>? FromCache(TicketQuery query) =>
        _cache.TryGetValue(query, out var entry) && entry.ExpiresAt > timeProvider.GetUtcNow() ? entry.Offers : null;

    private async Task WaitForTurnAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (now < _pausedUntil)
            {
                throw new SiteRefusedException($"{Site} is paused until {_pausedUntil:u} after a refusal.");
            }

            if (_nextRequestAt > now)
            {
                await Task.Delay(_nextRequestAt - now, timeProvider, cancellationToken);
            }

            _nextRequestAt = timeProvider.GetUtcNow() + requestSpacing;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Asks the site and returns the JSON it answered with.</summary>
    /// <exception cref="SiteRefusedException">The site turned the visit away or asked for a check.</exception>
    protected abstract Task<string> LoadAsync(TicketQuery query, CancellationToken cancellationToken);

    /// <summary>Must throw on an unexpected format: an empty list means "nothing on sale".</summary>
    protected abstract IReadOnlyList<TicketOffer> Parse(string body, TicketQuery query);

    protected static DateTimeOffset ParseTashkentTime(string text, params string[] formats) =>
        new(DateTime.ParseExact(text, formats, CultureInfo.InvariantCulture), TashkentOffset);

    private async Task<IReadOnlyList<TicketOffer>> ReadAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        string body;
        try
        {
            body = await LoadAsync(query, cancellationToken);
            _refusals = 0;
        }
        catch (SiteRefusedException refusal)
        {
            // Do not keep knocking when the site refuses: honour its wait time, or wait longer after each refusal.
            var pause = refusal.RetryAfter ?? FirstPause * Math.Pow(2, Math.Min(_refusals, 10));
            _refusals++;
            _pausedUntil = timeProvider.GetUtcNow() + (pause < LongestPause ? pause : LongestPause);
            throw;
        }

        try
        {
            return Parse(body, query);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidDataException)
        {
            // Loading the same page again at once would not make it readable.
            _unreadableUntil[query] = timeProvider.GetUtcNow() + cacheDuration;
            throw new InvalidDataException($"{Site} sent trips the bot cannot read: {exception.Message}", exception);
        }
    }
}
