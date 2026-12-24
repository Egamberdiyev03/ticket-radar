using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Admin;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Persistence;
using TicketRadar.Infrastructure.Providers.Aviasales;
using TicketRadar.Infrastructure.Providers.Avtoticket;
using TicketRadar.Infrastructure.Providers.Fake;
using TicketRadar.Infrastructure.Providers.Railway;
using TicketRadar.Infrastructure.Providers.Web;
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

        services.AddSingleton<AdminService>();
        services.AddSingleton<BroadcastService>();

        // Ticket sources: one line each. Replace the fakes here once real providers exist.
        services.AddValidatedOptions<FakeProviderOptions>(configuration, FakeProviderOptions.Section);
        var fakes = configuration.GetValue($"{FakeProviderOptions.Section}:{nameof(FakeProviderOptions.Enabled)}", true);
        services.AddFlightProvider(configuration, fakes);
        services.AddSingleton<SharedBrowser>();
        services.AddTrainProvider(configuration, fakes);
        services.AddBusProvider(configuration, fakes);

        return services;
    }

    /// <summary>The real source needs a token; without it flights are invented, or not offered at all.</summary>
    private static void AddFlightProvider(this IServiceCollection services, IConfiguration configuration, bool fakes)
    {
        services.AddValidatedOptions<AviasalesOptions>(configuration, AviasalesOptions.Section);
        if (!string.IsNullOrWhiteSpace(configuration[$"{AviasalesOptions.Section}:{nameof(AviasalesOptions.Token)}"]))
        {
            services.AddSingleton<IAviasalesApi, AviasalesApi>();
            services.AddSingleton<ITicketProvider, AviasalesProvider>();
        }
        else if (fakes)
        {
            services.AddSingleton<ITicketProvider, FakeFlightProvider>();
        }
    }

    /// <summary>The real source needs a browser on this machine; without it the bot runs on invented trips.</summary>
    private static void AddTrainProvider(this IServiceCollection services, IConfiguration configuration, bool fakes)
    {
        services.AddValidatedOptions<RailwayOptions>(configuration, RailwayOptions.Section);
        if (configuration.GetValue<bool>($"{RailwayOptions.Section}:{nameof(RailwayOptions.Enabled)}"))
        {
            services.AddSingleton<IRailwaySite, RailwayBrowser>();
            services.AddSingleton<ITicketProvider, RailwayProvider>();
        }
        else if (fakes)
        {
            services.AddSingleton<ITicketProvider, FakeTrainProvider>();
        }
    }

    /// <summary>Works like the train source.</summary>
    private static void AddBusProvider(this IServiceCollection services, IConfiguration configuration, bool fakes)
    {
        services.AddValidatedOptions<AvtoticketOptions>(configuration, AvtoticketOptions.Section);
        if (configuration.GetValue<bool>($"{AvtoticketOptions.Section}:{nameof(AvtoticketOptions.Enabled)}"))
        {
            services.AddSingleton<IAvtoticketSite, AvtoticketBrowser>();
            services.AddSingleton<ITicketProvider, AvtoticketProvider>();
        }
        else if (fakes)
        {
            services.AddSingleton<ITicketProvider, FakeBusProvider>();
        }
    }

    public static void AddValidatedOptions<T>(this IServiceCollection services, IConfiguration configuration, string section)
        where T : class =>
        services.AddOptions<T>().Bind(configuration.GetSection(section)).ValidateDataAnnotations().ValidateOnStart();
}
