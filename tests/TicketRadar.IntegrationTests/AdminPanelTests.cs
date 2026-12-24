using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Notifications;
using TicketRadar.Core.Providers;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Worker.Bot;

namespace TicketRadar.IntegrationTests;

public class AdminPanelTests(PostgresFixture postgres)
{
    private const long Admin = 100;
    private const long User = 1;
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly SearchDraft Draft = new()
    {
        Transport = TransportType.Train, FromCode = "TAS", ToCode = "SKD", Date = new(2027, 1, 10),
    };

    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2027-01-09T06:00:00Z"));
    private readonly RecordingMessenger _telegram = new();
    private readonly StubProvider _train = new();

    private AdminBot Bot(TestDatabase db, long? admin = Admin) => new(
        db,
        new TicketSearchService([_train], Options.Create(new PollingOptions()), _time, NullLogger<TicketSearchService>.Instance),
        _telegram, _time, admin);

    private async Task<BotReply> Say(AdminBot bot, string text, long from = Admin, string? name = null, string? username = null)
    {
        await bot.Dialog.HandleAsync(new BotInput(from, from, text, Name: name, Username: username), Ct);
        return _telegram.LastTo(from);
    }

    private async Task<BotReply> Press(AdminBot bot, string data, long from = Admin)
    {
        await bot.Dialog.HandleAsync(new BotInput(from, from, "", new ButtonPress("cb", data, 7), from == Admin ? "Boss" : null), Ct);
        return _telegram.LastTo(from);
    }

    private static string DataOf(BotReply screen, string prefix) =>
        screen.Rows.SelectMany(r => r).Single(b => b.Data.StartsWith(prefix)).Data;

    [Fact]
    public async Task Nobody_but_the_admin_can_use_the_panel()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var target = await db.AddUserAsync(5);
        foreach (var admin in new long?[] { Admin, null })
        {
            var bot = Bot(db, admin);
            Assert.DoesNotContain("Admin", (await Say(bot, "/admin", User)).Text);
            foreach (var data in new[] { "adm:home", "adm:users:0", $"adm:user:{target.Id}:0", $"adm:ban:{target.Id}:0", "adm:subs", "adm:health", "adm:write", "adm:send:1" })
            {
                Assert.Contains("eskirgan", (await Press(bot, data, User)).Text);
            }
        }

        await using var context = db.CreateDbContext();
        Assert.False(await context.Users.AnyAsync(u => u.IsBanned, Ct));
        Assert.False(await context.DialogStates.AnyAsync(s => s.Step == DialogStep.BroadcastInput, Ct));
    }

    [Fact]
    public async Task Admin_can_still_subscribe_like_everyone_else()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var bot = Bot(db);
        await Say(bot, "/admin");
        await Press(bot, "adm:write");
        await Say(bot, "/search");
        foreach (var data in new[] { "transport:Train", "from:TAS", "to:SKD", "date:2027-01-10" })
        {
            await Press(bot, data);
        }

        Assert.Contains("Obuna yoqildi", (await Press(bot, "go:subscribe")).Text);
    }

    [Fact]
    public async Task Users_are_counted_listed_and_kept_up_to_date()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var bot = Bot(db);
        await Say(bot, "/start", User, "Ali", "old_name");
        for (var id = 2; id <= 9; id++)
        {
            await Say(bot, "/start", id, $"User {id}");
        }

        _time.SetUtcNow(DateTimeOffset.Parse("2027-01-09T19:30:00Z")); // already the 10th in Tashkent
        await Say(bot, "/start", User, "Ali Valiyev", "ali");
        await using var context = db.CreateDbContext();
        var ali = await context.Users.AsNoTracking().SingleAsync(u => u.TelegramUserId == User, Ct);
        await bot.Subscriptions.SubscribeAsync(ali.Id, Draft, Ct);
        await Say(bot, "/admin", name: "Boss");

        var list = await Press(bot, "adm:users:0");
        Assert.Contains("Foydalanuvchilar: 10\nBugun qo'shilgan: 1\nFaol obunasi bor: 1", list.Text);
        Assert.Equal("Boss", list.Rows[0][0].Text);
        list = await Press(bot, DataOf(list, "adm:users:1"));

        var card = await Press(bot, list.Rows.SelectMany(r => r).Single(b => b.Text == "Ali Valiyev (@ali)").Data);
        Assert.Contains("@ali", card.Text);
        Assert.Contains("Chat ID: 1\n", card.Text);
        Assert.Contains("Toshkent → Samarqand, 10.01.2027", card.Text);
        Assert.Contains("Ommabop", (await Press(bot, "adm:subs")).Text);
    }

    [Fact]
    public async Task Banned_user_is_refused_and_not_checked_until_unbanned()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var bot = Bot(db);
        await Say(bot, "/start", User);
        await using var context = db.CreateDbContext();
        var id = await context.Users.Select(u => u.Id).SingleAsync(Ct);
        await bot.Subscriptions.SubscribeAsync(id, Draft, Ct);

        var card = await Press(bot, $"adm:user:{id}:0");
        card = await Press(bot, DataOf(card, "adm:ban:"));
        Assert.Contains("bloklagansiz", card.Text);
        Assert.Contains("cheklangan", (await Say(bot, "/search", User)).Text);
        Assert.Contains("cheklangan", (await Press(bot, "menu:search", User)).Text);
        await bot.Checker.RunCycleAsync(Ct);
        Assert.Equal(0, _train.Calls);

        await Press(bot, DataOf(card, "adm:unban:"));
        Assert.Contains("Transport", (await Say(bot, "/search", User)).Text);
        await bot.Checker.RunCycleAsync(Ct);
        Assert.Equal(1, _train.Calls);
    }

    [Fact]
    public async Task Admin_cannot_ban_themselves_into_a_lockout()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var bot = Bot(db);
        await Say(bot, "/admin");
        await using var context = db.CreateDbContext();
        var id = await context.Users.Select(u => u.Id).SingleAsync(Ct);

        Assert.DoesNotContain((await Press(bot, $"adm:user:{id}:0")).Rows.SelectMany(r => r), b => b.Data.StartsWith("adm:ban"));
        await Press(bot, $"adm:ban:{id}:0");
        Assert.Contains("Admin panel", (await Say(bot, "/admin")).Text);
    }

    [Fact]
    public async Task Broadcast_is_confirmed_once_and_reaches_everyone_reachable()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var bot = Bot(db);
        for (var id = 1; id <= 4; id++)
        {
            await Say(bot, "/start", id);
        }

        await Say(bot, "/admin");
        await using var context = db.CreateDbContext();
        await context.Users.Where(u => u.TelegramUserId == 3).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsBanned, true), Ct);
        _telegram.Unavailable.Add(2);

        await Press(bot, "adm:write");
        Assert.Contains("uzun", (await Say(bot, new string('x', 4000))).Text);
        Assert.Contains("matn yo'q", (await Say(bot, "")).Text);
        var first = await Say(bot, "Birinchi");
        await Press(bot, "adm:write");
        var preview = await Say(bot, "Yangilik!");
        Assert.Contains("3 kishiga", preview.Text);
        await bot.Sender.SendPendingAsync(Ct);
        Assert.Empty(_telegram.To("Yangilik!"));

        Assert.Contains("eskirgan", (await Press(bot, DataOf(first, "adm:send:"))).Text);
        Assert.Contains("yuborilyapti", (await Press(bot, DataOf(preview, "adm:send:"))).Text);
        Assert.Contains("allaqachon", (await Press(bot, DataOf(preview, "adm:send:"))).Text);
        await bot.Sender.SendPendingAsync(Ct);
        await bot.Sender.SendPendingAsync(Ct);

        Assert.Equal([1, 4], _telegram.To("Yangilik!"));
        Assert.Empty(_telegram.To("Birinchi"));
        Assert.Contains("Yetib bordi: 2\nYetib bormadi: 1", _telegram.LastTo(Admin).Text);
        Assert.True(await context.Users.Where(u => u.TelegramUserId == 2).Select(u => u.IsBlocked).SingleAsync(Ct));
    }

    [Fact]
    public async Task Broadcast_continues_after_a_restart_without_repeats()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var first = await db.AddUserAsync(1);
        await db.AddUserAsync(2);
        await using (var context = db.CreateDbContext())
        {
            context.Add(new Broadcast { Text = "Davomi", StartedAt = DateTimeOffset.UtcNow, LastUserId = first.Id, Delivered = 1 });
            await context.SaveChangesAsync(Ct);
        }

        await Bot(db).Sender.SendPendingAsync(Ct);

        Assert.Equal([2], _telegram.To("Davomi"));
        Assert.Contains("Yetib bordi: 2", _telegram.LastTo(Admin).Text);
    }

    [Fact]
    public async Task Health_shows_sources_and_the_last_cycle()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        var bot = Bot(db);
        await bot.Subscriptions.SubscribeAsync((await db.AddUserAsync()).Id, Draft, Ct);
        Assert.Contains("hali tekshirilmagan", (await Press(bot, "adm:health")).Text);

        _train.Error = new HttpRequestException("site is down");
        await bot.Checker.RunCycleAsync(Ct);
        await bot.Checker.RunCycleAsync(Ct);
        var screen = await Press(bot, "adm:health");
        Assert.Contains("ketma-ket xatolar: 2", screen.Text);
        Assert.Contains("site is down", screen.Text);
        Assert.Contains("✅ Oxirgi tekshiruv: 09.01.2027 11:00", screen.Text);

        _train.Error = null;
        await bot.Checker.RunCycleAsync(Ct);
        Assert.DoesNotContain("ketma-ket", (await Press(bot, "adm:health")).Text);
        _time.Advance(TimeSpan.FromMinutes(11));
        Assert.Contains("⚠️ Oxirgi tekshiruv", (await Press(bot, "adm:health")).Text);
    }

    [Fact]
    public async Task Id_command_tells_the_chat_id()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        Assert.Contains("42", (await Say(Bot(db, null), "/id", 42)).Text);
    }

    private sealed class StubProvider : ITicketProvider
    {
        public string Name => "stub";
        public TransportType Transport => TransportType.Train;
        public Exception? Error { get; set; }
        public int Calls { get; private set; }

        public Task<IReadOnlyList<TicketOffer>> SearchAsync(TicketQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            return Error is null ? Task.FromResult<IReadOnlyList<TicketOffer>>([]) : throw Error;
        }
    }

    private sealed class RecordingMessenger : IBotMessenger
    {
        private readonly List<(long ChatId, BotReply Reply)> _sent = [];

        public HashSet<long> Unavailable { get; } = [];

        public BotReply LastTo(long chatId) => _sent.Last(s => s.ChatId == chatId).Reply;

        /// <summary>The chats that got exactly this text.</summary>
        public IEnumerable<long> To(string text) => _sent.Where(s => s.Reply.Text == text).Select(s => s.ChatId);

        public Task SendAsync(long chatId, BotReply reply, CancellationToken cancellationToken)
        {
            Assert.InRange(reply.Text.Length, 1, 4096);
            if (Unavailable.Contains(chatId))
            {
                throw new RecipientUnavailableException("blocked");
            }

            _sent.Add((chatId, reply));
            return Task.CompletedTask;
        }

        public Task EditAsync(long chatId, int messageId, BotReply reply, CancellationToken cancellationToken) =>
            SendAsync(chatId, reply, cancellationToken);

        public Task AnswerButtonAsync(string callbackId, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
