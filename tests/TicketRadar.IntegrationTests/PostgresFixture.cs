using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using TicketRadar.Core.Entities;
using TicketRadar.Infrastructure.Persistence;

[assembly: AssemblyFixture(typeof(TicketRadar.IntegrationTests.PostgresFixture))]

namespace TicketRadar.IntegrationTests;

/// <summary>
/// Real PostgreSQL: a throwaway container, or the server in TICKETRADAR_TEST_DB when Docker is unavailable.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private PostgreSqlContainer? _container;
    private string _serverConnectionString = "";

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("TICKETRADAR_TEST_DB") is { Length: > 0 } external)
        {
            _serverConnectionString = external;
            return;
        }

        _container = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await _container.StartAsync();
        _serverConnectionString = _container.GetConnectionString();
    }

    /// <summary>Creates a migrated database that belongs to one test.</summary>
    public async Task<TestDatabase> CreateDatabaseAsync()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(_serverConnectionString)
        {
            Database = $"ticketradar_test_{Guid.NewGuid():N}",
            Pooling = false,
        }.ConnectionString;

        var database = new TestDatabase(connectionString);
        await using var db = database.CreateDbContext();
        await db.Database.MigrateAsync();
        return database;
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}

public sealed class TestDatabase(string connectionString) : IDbContextFactory<TicketRadarDbContext>, IAsyncDisposable
{
    public string ConnectionString => connectionString;

    public TicketRadarDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<TicketRadarDbContext>().UseNpgsql(connectionString).Options);

    public async Task<BotUser> AddUserAsync(long telegramId = 1)
    {
        await using var db = CreateDbContext();
        var user = new BotUser { TelegramUserId = telegramId, ChatId = telegramId, CreatedAt = DateTimeOffset.UtcNow };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async ValueTask DisposeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }
}
