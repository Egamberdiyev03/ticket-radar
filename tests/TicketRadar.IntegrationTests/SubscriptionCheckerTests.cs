using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Notifications;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Subscriptions;

namespace TicketRadar.IntegrationTests;

public class SubscriptionCheckerTests(PostgresFixture postgres)
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly DateOnly Date = new(2027, 1, 10);
    private static readonly SearchDraft TrainDraft = new()
    {
        Transport = TransportType.Train, FromCode = "TAS", ToCode = "SKD", Date = Date,
    };

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2027-01-09T06:00:00Z"));
    private readonly RecordingNotifier _notifier = new();
    private readonly StubProvider _train = new("train", TransportType.Train);
    private readonly StubProvider _bus = new("bus", TransportType.Bus);

    private static TicketOffer Offer(string key = "A", decimal price = 100, int seats = 3)
    {
        var departure = new DateTimeOffset(Date.ToDateTime(new(9, 0)), TimeSpan.FromHours(5));
        return new TicketOffer(key, "c", key, departure, departure.AddHours(2), "Kupe", price, seats);
    }

    private SubscriptionService Subscriptions(TestDatabase db) =>
        new(db, Options.Create(new SubscriptionOptions()), _time);

    private SubscriptionChecker Checker(TestDatabase db, params ITicketProvider[] providers)
    {
        var options = Options.Create(new PollingOptions { ProviderTimeout = TimeSpan.FromSeconds(1) });
        var search = new TicketSearchService(
            providers.Length > 0 ? providers : [_train, _bus], options, _time, NullLogger<TicketSearchService>.Instance);
        return new SubscriptionChecker(
            db, Subscriptions(db), search, _notifier, options, _time, NullLogger<SubscriptionChecker>.Instance);
    }

    [Fact]
    public async Task Offer_is_announced_once_and_again_only_after_selling_out()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        await Subscriptions(db).SubscribeAsync((await db.AddUserAsync()).Id, TrainDraft, Ct);
        var checker = Checker(db);

        await checker.RunCycleAsync(Ct);
        Assert.Empty(_notifier.Sent);

        _train.Offers = [Offer()];
        await checker.RunCycleAsync(Ct);
        await checker.RunCycleAsync(Ct);
        _train.Offers = [Offer(price: 50, seats: 1)];
        await Checker(db).RunCycleAsync(Ct); // a new instance: memory of sent messages is in the database
        Assert.Single(_notifier.Sent);

        _train.Offers = [Offer(seats: 0)];
        await checker.RunCycleAsync(Ct);
        _train.Offers = [Offer()];
        await checker.RunCycleAsync(Ct);
        Assert.Equal(2, _notifier.Sent.Count);
    }

    [Fact]
    public async Task Provider_failure_does_not_stop_others_or_reset_known_offers()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        await Subscriptions(db).SubscribeAsync(user.Id, TrainDraft, Ct);
        await Subscriptions(db).SubscribeAsync(user.Id, TrainDraft with { Transport = TransportType.Bus }, Ct);
        _train.Offers = [Offer()];
        var checker = Checker(db);
        await checker.RunCycleAsync(Ct);

        _train.Error = new HttpRequestException("down");
        _bus.Offers = [Offer("B")];
        await checker.RunCycleAsync(Ct);
        _train.Error = null;
        await checker.RunCycleAsync(Ct);

        Assert.Equal(["A", "B"], _notifier.Sent.Select(s => Assert.Single(s.Offers).OfferKey));
    }

    [Fact]
    public async Task Hanging_provider_is_cut_off_by_the_timeout()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        await Subscriptions(db).SubscribeAsync((await db.AddUserAsync()).Id, TrainDraft, Ct);
        _train.Offers = [Offer()];
        var hanging = new StubProvider("hanging", TransportType.Train) { Hang = true };

        var cycle = Checker(db, hanging, _train).RunCycleAsync(Ct);
        while (hanging.Queries.IsEmpty)
        {
            await Task.Delay(10, Ct);
        }

        _time.Advance(TimeSpan.FromSeconds(1));
        await cycle.WaitAsync(TimeSpan.FromSeconds(15), Ct);

        Assert.Single(_notifier.Sent);
    }

    [Fact]
    public async Task Equal_queries_share_one_request_but_filters_apply_individually()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var cheap = await db.AddUserAsync(1);
        var any = await db.AddUserAsync(2);
        await Subscriptions(db).SubscribeAsync(cheap.Id, TrainDraft with { MaxPrice = 100 }, Ct);
        await Subscriptions(db).SubscribeAsync(any.Id, TrainDraft, Ct);
        _train.Offers = [Offer("A", 100), Offer("B", 200)];

        await Checker(db).RunCycleAsync(Ct);

        Assert.Single(_train.Queries);
        Assert.Single(_notifier.Sent.Single(s => s.UserId == cheap.Id).Offers);
        Assert.Equal(2, _notifier.Sent.Single(s => s.UserId == any.Id).Offers.Count);
    }

    [Fact]
    public async Task Failed_delivery_is_retried_and_does_not_affect_other_users()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var first = await db.AddUserAsync(1);
        var second = await db.AddUserAsync(2);
        await Subscriptions(db).SubscribeAsync(first.Id, TrainDraft, Ct);
        await Subscriptions(db).SubscribeAsync(second.Id, TrainDraft, Ct);
        _train.Offers = [Offer()];
        var checker = Checker(db);

        _notifier.FailFor[first.Id] = new HttpRequestException("network");
        await checker.RunCycleAsync(Ct);
        Assert.Equal(second.Id, Assert.Single(_notifier.Sent).UserId);

        _notifier.FailFor.Clear();
        await checker.RunCycleAsync(Ct);
        Assert.Equal([second.Id, first.Id], _notifier.Sent.Select(s => s.UserId));
    }

    [Fact]
    public async Task Blocked_user_is_skipped_until_they_return()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        await Subscriptions(db).SubscribeAsync(user.Id, TrainDraft, Ct);
        _train.Offers = [Offer()];
        _notifier.FailFor[user.Id] = new RecipientUnavailableException("blocked");
        var checker = Checker(db);

        await checker.RunCycleAsync(Ct);
        await checker.RunCycleAsync(Ct);
        Assert.Single(_train.Queries);

        _notifier.FailFor.Clear();
        await using (var context = db.CreateDbContext())
        {
            Assert.True((await context.Users.SingleAsync(Ct)).IsBlocked);
            await context.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.IsBlocked, false), Ct);
        }

        await checker.RunCycleAsync(Ct);
        Assert.Single(_notifier.Sent);
    }

    [Fact]
    public async Task Past_and_cancelled_subscriptions_are_not_checked()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        var service = Subscriptions(db);
        await service.SubscribeAsync(user.Id, TrainDraft, Ct);
        await service.SubscribeAsync(user.Id, TrainDraft with { Date = Date.AddDays(5) }, Ct);
        await service.CancelAsync(user.Id, (await service.GetActiveAsync(user.Id, Ct))[1].Id, Ct);
        _time.SetUtcNow(DateTimeOffset.Parse("2027-01-11T06:00:00Z"));

        await Checker(db).RunCycleAsync(Ct);

        Assert.Empty(_train.Queries);
        await using var context = db.CreateDbContext();
        Assert.Equal(
            [SubscriptionStatus.Expired, SubscriptionStatus.Cancelled],
            await context.Subscriptions.OrderBy(s => s.TravelDate).Select(s => s.Status).ToListAsync(Ct));
    }

    [Fact]
    public async Task Long_outage_is_reported_once_and_so_is_the_recovery()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var user = await db.AddUserAsync();
        await Subscriptions(db).SubscribeAsync(user.Id, TrainDraft, Ct);
        var checker = Checker(db);

        _train.Error = new InvalidOperationException("down");
        await checker.RunCycleAsync(Ct);
        _time.Advance(TimeSpan.FromMinutes(29));
        await checker.RunCycleAsync(Ct);
        Assert.Empty(_notifier.Outages);

        _time.Advance(TimeSpan.FromMinutes(1));
        await checker.RunCycleAsync(Ct);
        await checker.RunCycleAsync(Ct);
        Assert.Equal([(user.Id, false)], _notifier.Outages);

        _train.Error = null;
        await checker.RunCycleAsync(Ct);
        await checker.RunCycleAsync(Ct);
        Assert.Equal([(user.Id, false), (user.Id, true)], _notifier.Outages);
    }

    private sealed class StubProvider(string name, TransportType transport) : ITicketProvider
    {
        public string Name => name;
        public TransportType Transport => transport;
        public IReadOnlyList<TicketOffer> Offers { get; set; } = [];
        public Exception? Error { get; set; }
        public bool Hang { get; init; }
        public ConcurrentQueue<TicketQuery> Queries { get; } = [];

        public async Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken)
        {
            Queries.Enqueue(query);
            if (Hang)
            {
                await Task.Delay(Timeout.Infinite, CancellationToken.None);
            }

            return Error is null ? Offers : throw Error;
        }
    }

    private sealed class RecordingNotifier : IOfferNotifier
    {
        public List<(long UserId, IReadOnlyList<TicketOffer> Offers)> Sent { get; } = [];
        public Dictionary<long, Exception> FailFor { get; } = [];

        public Task NotifyAsync(Subscription subscription, IReadOnlyList<TicketOffer> offers, CancellationToken cancellationToken)
        {
            if (FailFor.TryGetValue(subscription.UserId, out var error))
            {
                throw error;
            }

            Sent.Add((subscription.UserId, offers));
            return Task.CompletedTask;
        }

        public List<(long UserId, bool Recovered)> Outages { get; } = [];

        public Task NotifyOutageAsync(Subscription subscription, bool recovered, CancellationToken cancellationToken)
        {
            Outages.Add((subscription.UserId, recovered));
            return Task.CompletedTask;
        }
    }
}
