using Microsoft.EntityFrameworkCore;
using Npgsql;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;

namespace TicketRadar.IntegrationTests;

public class SchemaTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Migrations_match_the_model()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        await using var context = db.CreateDbContext();
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Only_one_open_notification_per_offer_is_allowed()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        await using var context = db.CreateDbContext();
        var subscription = new Subscription
        {
            UserId = user.Id, FromCode = "TAS", ToCode = "SKD", TravelDate = new(2027, 1, 10), CreatedAt = DateTimeOffset.UtcNow,
        };
        Notification New(DateTimeOffset? goneAt) => new()
        {
            Subscription = subscription, Provider = "p", OfferKey = "k", CreatedAt = DateTimeOffset.UtcNow, GoneAt = goneAt,
        };

        context.AddRange(New(DateTimeOffset.UtcNow), New(DateTimeOffset.UtcNow), New(null));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        context.Add(New(null));
        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => context.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    [Fact]
    public async Task Dialog_draft_round_trips_as_json()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        var draft = new SearchDraft { Transport = TransportType.Bus, Date = new(2027, 1, 10), TimeFrom = new(6, 30), MaxPrice = 5.5m };

        await using (var context = db.CreateDbContext())
        {
            context.Add(new DialogState { UserId = user.Id, Step = DialogStep.Filters, Draft = draft, UpdatedAt = DateTimeOffset.UtcNow });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var fresh = db.CreateDbContext();
        Assert.Equal(draft, (await fresh.DialogStates.SingleAsync(TestContext.Current.CancellationToken)).Draft);
    }
}
