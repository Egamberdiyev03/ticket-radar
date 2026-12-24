using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Providers.Fake;
using TicketRadar.Infrastructure.Subscriptions;
using TicketRadar.Worker.Bot;

namespace TicketRadar.IntegrationTests;

public class BotDialogTests(PostgresFixture postgres)
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2027-01-09T06:00:00Z"));
    private readonly FakeMessenger _telegram = new();

    private BotDialog Dialog(TestDatabase db, params ITicketProvider[] providers)
    {
        var search = new TicketSearchService(
            providers.Length > 0 ? providers : [new FakeTrainProvider(Options.Create(new FakeProviderOptions()), _time)],
            Options.Create(new PollingOptions()), _time, NullLogger<TicketSearchService>.Instance);
        var subscriptions = new SubscriptionService(db, Options.Create(new SubscriptionOptions { MaxPerUser = 2 }), _time);
        return new BotDialog(new DialogStore(db, _time), subscriptions, search, _telegram, _time);
    }

    private async Task<BotReply> Say(BotDialog dialog, string text, long user = 1)
    {
        await dialog.HandleAsync(new BotInput(user, user, text), Ct);
        return _telegram.Last;
    }

    /// <summary>Presses a button that is really on the last screen.</summary>
    private async Task<BotReply> Press(BotDialog dialog, string data)
    {
        Assert.Contains(_telegram.Last.Rows.SelectMany(r => r), b => b.Data == data);
        return await Force(dialog, data);
    }

    private async Task<BotReply> Force(BotDialog dialog, string data, long user = 1)
    {
        await dialog.HandleAsync(new BotInput(user, user, "", new ButtonPress("cb", data, 7)), Ct);
        return _telegram.Last;
    }

    private async Task<BotReply> ReachFilters(BotDialog dialog, string to = "SKD")
    {
        await Say(dialog, "/search");
        await Press(dialog, "transport:Train");
        await Press(dialog, "from:TAS");
        await Press(dialog, $"to:{to}");
        return await Press(dialog, "date:2027-01-10");
    }

    [Fact]
    public async Task User_filters_searches_subscribes_and_deletes()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        var screen = await ReachFilters(dialog);
        Assert.Contains("Toshkent → Samarqand, 10.01.2027", screen.Text);

        await Press(dialog, "f:time");
        await Say(dialog, "05:00-23:00");
        await Press(dialog, "f:class");
        await Press(dialog, "class:Kupe");
        await Press(dialog, "f:price");
        screen = await Say(dialog, "900 000");
        Assert.Contains("05:00–23:00, Kupe, 900 000 so'm gacha", screen.Text);

        screen = await Press(dialog, "go:search");
        Assert.DoesNotContain("Platskart", screen.Text);

        Assert.Contains("Obuna yoqildi", (await Press(dialog, "go:subscribe")).Text);
        await using (var context = db.CreateDbContext())
        {
            var saved = await context.Subscriptions.SingleAsync(Ct);
            Assert.Equal(new OfferFilter(new(5, 0), new(23, 0), "Kupe", 900_000), saved.ToFilter());
        }

        screen = await Say(dialog, "/subscriptions");
        var delete = screen.Rows.SelectMany(r => r).Single(b => b.Data.StartsWith("sub:"));
        Assert.Contains("Faol obuna yo'q", (await Press(dialog, delete.Data)).Text);
    }

    [Fact]
    public async Task Every_step_goes_back_to_the_one_before_it()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        await ReachFilters(dialog);
        foreach (var data in new[] { "f:time", "f:class", "f:price", "go:search" })
        {
            await Press(dialog, data);
            Assert.Contains("Filtrlar ixtiyoriy", (await Press(dialog, "f:back")).Text);
        }

        Assert.Contains("Sanani tanlang", (await Press(dialog, "back:Filters")).Text);
        Assert.Contains("eskirgan", (await Force(dialog, "back:Filters")).Text); // a double tap
        Assert.Contains("Toshkent → qayerga?", (await Force(dialog, "back:Date")).Text);
        Assert.Contains("Qayerdan?", (await Press(dialog, "back:To")).Text);
        Assert.Contains("Transport turini", (await Press(dialog, "back:From")).Text);
        Assert.Contains("Salom!", (await Press(dialog, "menu:home")).Text);
        await Say(dialog, "/subscriptions");
        Assert.Contains("Salom!", (await Press(dialog, "menu:home")).Text);
    }

    [Fact]
    public async Task Going_back_to_another_transport_drops_the_old_filters()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var fakes = Options.Create(new FakeProviderOptions());
        var dialog = Dialog(db, new FakeTrainProvider(fakes, _time), new FakeBusProvider(fakes, _time));
        await ReachFilters(dialog);
        await Press(dialog, "f:class");
        Assert.Contains("Kupe", (await Press(dialog, "class:Kupe")).Text);

        foreach (var data in new[] { "back:Filters", "back:Date", "back:To", "back:From", "transport:Bus", "from:1726" })
        {
            await Press(dialog, data);
        }

        await Force(dialog, "to:1710220866");
        Assert.DoesNotContain("Kupe", (await Press(dialog, "date:2027-01-10")).Text);
    }

    [Fact]
    public async Task Half_finished_search_survives_a_restart()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        await Say(Dialog(db), "/search");
        await Press(Dialog(db), "transport:Train");
        await Press(Dialog(db), "from:TAS");
        Assert.Contains("Sanani tanlang", (await Press(Dialog(db), "to:BHK")).Text);
    }

    [Theory]
    [InlineData("go:subscribe")]
    [InlineData("class:Kupe")]
    [InlineData("from:TAS")]
    [InlineData("date:2027-01-10")]
    [InlineData("sub:abc")]
    [InlineData("nonsense")]
    public async Task Stale_or_forged_buttons_are_rejected(string data)
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        await Say(dialog, "/search");
        Assert.Contains("eskirgan", (await Force(dialog, data)).Text);
    }

    [Fact]
    public async Task Values_outside_the_catalog_are_rejected()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        await Say(dialog, "/search");
        Assert.Contains("eskirgan", (await Force(dialog, "transport:7")).Text);
        await Force(dialog, "transport:Train");
        Assert.Contains("eskirgan", (await Force(dialog, "from:IST")).Text); // flights only
        await Force(dialog, "from:TAS");
        Assert.Contains("eskirgan", (await Force(dialog, "to:TAS")).Text);
    }

    [Fact]
    public async Task Every_bus_stop_can_be_reached_through_its_region()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db, new FakeBusProvider(Options.Create(new FakeProviderOptions()), _time));
        await Say(dialog, "/search");
        await Press(dialog, "transport:Bus");
        Assert.Equal(BusStops.All.Where(s => s.IsOrigin).Select(s => s.Code).Order(), (await ReachableStops(dialog, "from:")).Order());
        Assert.Contains("eskirgan", (await Force(dialog, "from:990001003")).Text); // Moscow is a destination only

        await Force(dialog, "from:1726");
        Assert.Equal(
            BusStops.All.Where(s => s.IsDestination && s.Code != "1726").Select(s => s.Code).Order(),
            (await ReachableStops(dialog, "to:")).Order());

        await Force(dialog, "to:1710220866");
        var screen = await Press(dialog, "date:2027-01-10");
        Assert.Contains("Toshkent → Chim", screen.Text);
        Assert.DoesNotContain(screen.Rows.SelectMany(r => r), b => b.Data == "f:class");
    }

    /// <summary>Opens every region by its button and collects the stops offered.</summary>
    private async Task<List<string>> ReachableStops(BotDialog dialog, string prefix)
    {
        var start = (await Force(dialog, "region:all")).Rows.SelectMany(r => r).ToList();
        var buttons = new List<Button>(start);
        foreach (var region in start.Where(b => b.Data.StartsWith("region:")))
        {
            await Press(dialog, region.Data);
            buttons.AddRange(_telegram.Last.Rows.SelectMany(r => r));
            await Press(dialog, "region:all");
        }

        return [.. buttons.Where(b => b.Data.StartsWith(prefix)).Select(b => b.Data[prefix.Length..])];
    }

    [Fact]
    public async Task Someone_elses_subscription_cannot_be_deleted()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        await ReachFilters(dialog);
        await Press(dialog, "go:subscribe");
        await using var context = db.CreateDbContext();
        var id = (await context.Subscriptions.SingleAsync(Ct)).Id;

        await Force(dialog, $"sub:{id}", user: 2);

        Assert.Equal(SubscriptionStatus.Active, await context.Subscriptions.Select(s => s.Status).SingleAsync(Ct));
    }

    [Fact]
    public async Task Bad_input_keeps_the_user_on_the_same_step()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        await Say(dialog, "/search");
        await Press(dialog, "transport:Train");
        await Press(dialog, "from:TAS");
        await Press(dialog, "to:SKD");
        Assert.Contains("tushunmadim", (await Say(dialog, "ertaga")).Text);
        Assert.Contains("bir yilgacha", (await Say(dialog, "08.01.2027")).Text);
        Assert.Contains("Filtrlar ixtiyoriy", (await Say(dialog, "10.01.2027")).Text);
    }

    [Fact]
    public async Task Old_draft_asks_for_a_new_date()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        await ReachFilters(dialog);
        _time.Advance(TimeSpan.FromDays(3));
        Assert.Contains("o'tib ketgan", (await Press(dialog, "go:subscribe")).Text);
    }

    [Fact]
    public async Task Failed_provider_is_mentioned_instead_of_no_seats()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db, new BrokenProvider());
        await ReachFilters(dialog);
        var screen = await Press(dialog, "go:search");
        Assert.Contains("javob bermadi", screen.Text);
        Assert.DoesNotContain("topilmadi", screen.Text);
    }

    [Fact]
    public async Task Limit_is_reported()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var dialog = Dialog(db);
        foreach (var to in new[] { "SKD", "BHK" })
        {
            await ReachFilters(dialog, to);
            await Press(dialog, "go:subscribe");
        }

        await ReachFilters(dialog, "NVI");
        Assert.Contains("chegaraga", (await Press(dialog, "go:subscribe")).Text);
    }

    private sealed class BrokenProvider : ITicketProvider
    {
        public string Name => "broken";
        public TransportType Transport => TransportType.Train;

        public Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken) =>
            throw new HttpRequestException("down");
    }

    private sealed class FakeMessenger : IBotMessenger
    {
        public BotReply Last { get; private set; } = new("");

        public Task SendAsync(long chatId, BotReply reply, CancellationToken cancellationToken)
        {
            // Telegram's own limits.
            Assert.InRange(reply.Text.Length, 1, 4096);
            Assert.All(reply.Rows.SelectMany(r => r), b => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(b.Data), 1, 64));
            Last = reply;
            return Task.CompletedTask;
        }

        public Task EditAsync(long chatId, int messageId, BotReply reply, CancellationToken cancellationToken) =>
            SendAsync(chatId, reply, cancellationToken);

        public Task AnswerButtonAsync(string callbackId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
