using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Persistence;
using TicketRadar.Infrastructure.Providers.Avtoticket;
using TicketRadar.Infrastructure.Providers.Fake;
using TicketRadar.Infrastructure.Subscriptions;

namespace TicketRadar.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Postgres");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Postgres is not set. Use user-secrets or the ConnectionStrings__Postgres environment variable.");
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContextFactory<TicketRadarDbContext>(options => options.UseNpgsql(connectionString));
        services.AddHostedService<DatabaseMigrator>();

        services.AddValidatedOptions<SubscriptionOptions>(configuration, SubscriptionOptions.Section);
        services.AddSingleton<SubscriptionService>();

        services.AddValidatedOptions<PollingOptions>(configuration, PollingOptions.Section);
        services.AddSingleton<TicketSearchService>();
        services.AddSingleton<SubscriptionChecker>();

        // Ticket sources: one line each. Replace the fakes here once real providers exist.
        services.AddValidatedOptions<FakeProviderOptions>(configuration, FakeProviderOptions.Section);
        services.AddSingleton<ITicketProvider, FakeTrainProvider>();
        services.AddSingleton<ITicketProvider, FakeFlightProvider>();
        services.AddBusProvider(configuration);

        return services;
    }

    /// <summary>The real source needs a token; without one the bot still runs on invented trips.</summary>
    private static void AddBusProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<AvtoticketOptions>(configuration, AvtoticketOptions.Section);
        if (string.IsNullOrWhiteSpace(configuration[$"{AvtoticketOptions.Section}:{nameof(AvtoticketOptions.Token)}"]))
        {
            services.AddSingleton<ITicketProvider, FakeBusProvider>();
            return;
        }

        services.AddSingleton<ITicketProvider>(provider => new AvtoticketProvider(
            new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(10) }),
            provider.GetRequiredService<IOptions<AvtoticketOptions>>(),
            provider.GetRequiredService<TimeProvider>()));
    }

    public static void AddValidatedOptions<T>(this IServiceCollection services, IConfiguration configuration, string section)
        where T : class =>
        services.AddOptions<T>().Bind(configuration.GetSection(section)).ValidateDataAnnotations().ValidateOnStart();
}
