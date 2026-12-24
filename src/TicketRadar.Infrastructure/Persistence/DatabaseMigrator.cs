using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace TicketRadar.Infrastructure.Persistence;

/// <summary>Applies migrations before the other hosted services start.</summary>
internal sealed class DatabaseMigrator(IDbContextFactory<TicketRadarDbContext> dbFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
