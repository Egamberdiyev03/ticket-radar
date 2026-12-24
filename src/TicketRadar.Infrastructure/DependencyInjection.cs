using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TicketRadar.Infrastructure.Persistence;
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

        services.AddOptions<SubscriptionOptions>()
            .Bind(configuration.GetSection(SubscriptionOptions.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<SubscriptionService>();

        return services;
    }
}
