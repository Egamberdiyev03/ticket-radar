using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Telegram.Bot;
using TicketRadar.Infrastructure;
using TicketRadar.Worker;

namespace TicketRadar.IntegrationTests;

/// <summary>Runs the real host against a local stand-in for the Telegram API.</summary>
public class HostTests(PostgresFixture postgres)
{
    private const string Token = "123456:TEST-TOKEN";

    [Fact]
    public async Task Bot_answers_a_message_and_delivers_a_notification()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        using var telegram = new FakeTelegram();
        using var host = BuildHost(db, telegram, new()
        {
            ["Telegram:BotToken"] = Token,
            ["Telegram:AdminChatId"] = "42",
            ["Polling:Interval"] = "00:00:10",
            ["FakeProviders:ChangeInterval"] = "00:00:10",
        });
        await host.StartAsync(TestContext.Current.CancellationToken);

        telegram.Say("/start");
        await telegram.WaitForAsync("sendMessage", "Salom!");
        telegram.Say("/search");
        await telegram.WaitForAsync("sendMessage", "Transport turini");
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);
        foreach (var (data, expected) in new[]
        {
            ("transport:Bus", "Qayerdan"),
            ("from:1726", "qayerga"),
            ("to:1718", "Sanani"),
            ($"date:{date:yyyy-MM-dd}", "Filtrlar ixtiyoriy"),
            ("go:subscribe", "Obuna yoqildi"),
        })
        {
            telegram.Press(data);
            await telegram.WaitForAsync("editMessageText", expected);
        }

        await telegram.WaitForAsync("sendMessage", "Joy topildi", TimeSpan.FromSeconds(60));

        await telegram.WaitForAsync("setMyCommands", "admin");
        telegram.Say("/admin");
        await telegram.WaitForAsync("sendMessage", "Admin panel");
        await using (var context = db.CreateDbContext())
        {
            Assert.Equal("Test", (await context.Users.SingleAsync(TestContext.Current.CancellationToken)).Name);
        }

        await db.AddUserAsync(43);
        telegram.Press("adm:write");
        await telegram.WaitForAsync("editMessageText", "Hammaga yuboriladigan");
        telegram.Say("Yangilik");
        await telegram.WaitForAsync("sendMessage", "1 kishiga");
        telegram.Press("adm:send:1");
        await telegram.WaitForAsync("sendMessage", "Yetib bordi: 1");
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Names_of_older_users_are_loaded_from_telegram()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        await db.AddUserAsync(FakeTelegram.UnknownChat);
        await db.AddUserAsync(43);
        using var telegram = new FakeTelegram();
        using var host = BuildHost(db, telegram, new() { ["Telegram:BotToken"] = Token });
        await host.StartAsync(TestContext.Current.CancellationToken);

        await using var context = db.CreateDbContext();
        var known = context.Users.AsNoTracking().Where(u => u.TelegramUserId == 43);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!await known.AnyAsync(u => u.Name != null, TestContext.Current.CancellationToken))
        {
            Assert.True(DateTime.UtcNow < deadline, "The name was not loaded.");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        var user = await known.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(("Ali Valiyev", "ali"), (user.Name, user.Username));
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>compose.server.yaml passes an empty value when .env has no ADMIN_CHAT_ID.</summary>
    [Fact]
    public async Task Empty_admin_id_means_no_admin()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        using var telegram = new FakeTelegram();
        using var host = BuildHost(db, telegram, new() { ["Telegram:BotToken"] = Token, ["Telegram:AdminChatId"] = "" });
        await host.StartAsync(TestContext.Current.CancellationToken);

        telegram.Say("/admin");
        await telegram.WaitForAsync("sendMessage", "Salom!");
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Missing_token_stops_startup_with_a_clear_message()
    {
        await using var db = await postgres.CreateDatabaseAsync();
        using var telegram = new FakeTelegram();
        using var host = BuildHost(db, telegram, []);

        var error = await Assert.ThrowsAnyAsync<Exception>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains("Telegram:BotToken is not set", error.Message);
    }

    private static IHost BuildHost(TestDatabase db, FakeTelegram telegram, Dictionary<string, string?> settings)
    {
        var builder = new HostApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        settings["ConnectionStrings:Postgres"] = db.ConnectionString;
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddBot(builder.Configuration);
        builder.Services.AddSingleton<ITelegramBotClient>(
            _ => new TelegramBotClient(new TelegramBotClientOptions(Token, telegram.Url)));
        return builder.Build();
    }

    private sealed class FakeTelegram : IDisposable
    {
        public const long UnknownChat = 404;

        private readonly HttpListener _listener = new();
        private readonly ConcurrentQueue<object> _updates = [];
        private readonly ConcurrentQueue<(string Method, string Text)> _calls = [];
        private int _updateId;

        public FakeTelegram()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            Url = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            _listener.Prefixes.Add(Url + "/");
            _listener.Start();
            _ = Task.Run(ServeAsync);
        }

        public string Url { get; }

        private static object User => new { id = 42, is_bot = false, first_name = "Test" };

        private static object Message(string text) => new
        {
            message_id = 7, date = 1_800_000_000, chat = new { id = 42, type = "private", first_name = "Test" }, from = User, text,
        };

        public void Say(string text) =>
            _updates.Enqueue(new { update_id = Interlocked.Increment(ref _updateId), message = Message(text) });

        public void Press(string data) => _updates.Enqueue(new
        {
            update_id = Interlocked.Increment(ref _updateId),
            callback_query = new { id = "cb", from = User, chat_instance = "1", message = Message("screen"), data },
        });

        public async Task WaitForAsync(string method, string text, TimeSpan? timeout = null)
        {
            var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
            while (!_calls.Any(c => c.Method == method && c.Text.Contains(text)))
            {
                Assert.True(DateTime.UtcNow < deadline, $"No {method} with '{text}'. Got: {string.Join(" | ", _calls)}");
                await Task.Delay(50);
            }
        }

        public void Dispose() => _listener.Close();

        private static async Task RespondAsync(HttpListenerContext context, object answer)
        {
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(answer));
            context.Response.Close();
        }

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception) when (!_listener.IsListening)
                {
                    return;
                }

                using var reader = new StreamReader(context.Request.InputStream);
                var body = await reader.ReadToEndAsync();
                var method = context.Request.Url!.Segments[^1];
                object result = true;
                switch (method)
                {
                    case "getMe":
                        result = new { id = 1, is_bot = true, first_name = "Bot", username = "test_bot" };
                        break;
                    case "getUpdates":
                        await Task.Delay(50);
                        result = _updates.TryDequeue(out var update) ? new[] { update } : [];
                        break;
                    case "getChat" when JsonDocument.Parse(body).RootElement.GetProperty("chat_id").ToString() == $"{UnknownChat}":
                        context.Response.StatusCode = 400;
                        await RespondAsync(context, new { ok = false, error_code = 400, description = "Bad Request: chat not found" });
                        continue;
                    case "getChat":
                        result = new
                        {
                            id = 43, type = "private", first_name = "Ali", last_name = "Valiyev", username = "ali",
                            accent_color_id = 0, max_reaction_count = 11, accepted_gift_types = new { },
                        };
                        break;
                    case "setMyCommands":
                        _calls.Enqueue((method, body));
                        break;
                    case "sendMessage" or "editMessageText":
                        var text = JsonDocument.Parse(body).RootElement.GetProperty("text").GetString()!;
                        _calls.Enqueue((method, text));
                        result = Message(text);
                        break;
                }

                await RespondAsync(context, new { ok = true, result });
            }
        }
    }
}
