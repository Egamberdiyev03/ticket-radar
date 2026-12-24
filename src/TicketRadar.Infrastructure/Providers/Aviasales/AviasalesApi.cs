using System.Net;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Providers.Web;

namespace TicketRadar.Infrastructure.Providers.Aviasales;

/// <summary>The official Aviasales Data API: https://support.travelpayouts.com/hc/en-us/articles/203956163</summary>
public sealed class AviasalesApi : IAviasalesApi, IDisposable
{
    public const string Currency = "uzs";

    private readonly HttpClient _http;

    public AviasalesApi(IOptions<AviasalesOptions> options)
        : this(options, new SocketsHttpHandler
        {
            // Lets a long-running bot notice DNS changes, and never carries the token to another address.
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            AllowAutoRedirect = false,
        })
    {
    }

    public AviasalesApi(IOptions<AviasalesOptions> options, HttpMessageHandler handler)
    {
        _http = new HttpClient(handler) { BaseAddress = new Uri("https://api.travelpayouts.com/") };
        // In a header, because addresses end up in logs and error messages.
        _http.DefaultRequestHeaders.Add("X-Access-Token", options.Value.Token!.Trim());
    }

    public async Task<string> LoadPricesAsync(TicketQuery query, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(
            $"aviasales/v3/prices_for_dates?origin={query.FromCode}&destination={query.ToCode}" +
            $"&departure_at={query.Date:yyyy-MM-dd}&one_way=true&direct=false&sorting=price&limit=30&currency={Currency}",
            cancellationToken);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw new SiteRefusedException(
                $"api.travelpayouts.com answered {(int)response.StatusCode}.", response.Headers.RetryAfter?.Delta);
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public void Dispose() => _http.Dispose();
}
