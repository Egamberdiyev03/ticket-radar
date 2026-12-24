using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace TicketRadar.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c>, so adding a migration needs neither a bot token nor a database.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<TicketRadarDbContext>
{
    public TicketRadarDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TicketRadarDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Postgres") ?? "Host=localhost")
            .Options);
}
