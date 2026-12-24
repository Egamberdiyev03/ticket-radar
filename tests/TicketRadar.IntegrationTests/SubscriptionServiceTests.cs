using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Subscriptions;

namespace TicketRadar.IntegrationTests;

public class SubscriptionServiceTests(PostgresFixture postgres)
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2027-01-10T06:00:00Z"));

    private static readonly SearchDraft Draft = new()
    {
        Transport = TransportType.Train, FromCode = "TAS", ToCode = "SKD", Date = new(2027, 1, 10),
        TimeFrom = new(6, 0), TimeTo = new(12, 0), FareClass = "Kupe", MaxPrice = 250_000.50m,
    };

    private SubscriptionService Service(TestDatabase db, int max = 10) =>
        new(db, Options.Create(new SubscriptionOptions { MaxPerUser = max }), _time);

    [Fact]
    public async Task Subscription_round_trips_and_an_identical_one_is_not_added()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        var service = Service(db);

        Assert.Equal(SubscribeResult.Created, await service.SubscribeAsync(user.Id, Draft, Ct));
        Assert.Equal(SubscribeResult.AlreadyExists, await service.SubscribeAsync(user.Id, Draft, Ct));

        var saved = Assert.Single(await service.GetActiveAsync(user.Id, Ct));
        Assert.Equal(Draft.ToFilter(), saved.ToFilter());
        Assert.Equal(Draft.Date, saved.TravelDate);
    }

    [Fact]
    public async Task Limit_is_enforced_per_user_and_cancelling_frees_a_slot()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync(1);
        var other = await db.AddUserAsync(2);
        var service = Service(db, max: 1);

        await service.SubscribeAsync(user.Id, Draft, Ct);
        var second = Draft with { ToCode = "BHK" };
        Assert.Equal(SubscribeResult.LimitReached, await service.SubscribeAsync(user.Id, second, Ct));
        Assert.Equal(SubscribeResult.Created, await service.SubscribeAsync(other.Id, second, Ct));

        var id = (await service.GetActiveAsync(user.Id, Ct))[0].Id;
        Assert.False(await service.CancelAsync(other.Id, id, Ct));
        Assert.True(await service.CancelAsync(user.Id, id, Ct));
        Assert.False(await service.CancelAsync(user.Id, id, Ct));
        Assert.Equal(SubscribeResult.Created, await service.SubscribeAsync(user.Id, second, Ct));
    }

    [Fact]
    public async Task Subscription_expires_only_after_its_day_ends_in_tashkent()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        var service = Service(db);
        await service.SubscribeAsync(user.Id, Draft, Ct);

        _time.SetUtcNow(DateTimeOffset.Parse("2027-01-10T18:59:00Z"));
        Assert.Equal(0, await service.ExpirePastAsync(Ct));

        _time.SetUtcNow(DateTimeOffset.Parse("2027-01-10T19:00:00Z"));
        Assert.Equal(1, await service.ExpirePastAsync(Ct));

        await using var context = db.CreateDbContext();
        var expired = await context.Subscriptions.SingleAsync(Ct);
        Assert.Equal(SubscriptionStatus.Expired, expired.Status);
        Assert.NotNull(expired.ClosedAt);
    }
}
