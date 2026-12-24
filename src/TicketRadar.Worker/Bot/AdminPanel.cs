using System.Globalization;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Admin;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Subscriptions;

namespace TicketRadar.Worker.Bot;

/// <summary>
/// The /admin screens. Every message and button press is checked against the configured admin here,
/// so a forged button does nothing for anyone else.
/// </summary>
public sealed class AdminPanel(
    AdminService admin,
    BroadcastService broadcasts,
    SubscriptionService subscriptions,
    TicketSearchService search,
    SubscriptionChecker checker,
    DialogStore store,
    IOptions<TelegramOptions> options,
    TimeProvider timeProvider)
{
    private const string Prefix = "adm:";
    private const int UsersPerPage = 8;
    private const int MaxRoutesShown = 10;
    private const int MaxSubscriptionsShown = 10;

    /// <summary>Leaves room for the preview's own lines within Telegram's 4096 characters.</summary>
    private const int MaxBroadcastLength = 3500;

    /// <summary>A cycle rarely takes minutes, so a longer silence means that checking is stuck.</summary>
    private static readonly TimeSpan CycleOverdue = TimeSpan.FromMinutes(10);

    private static readonly Button Back = new("⬅️ Ortga", "adm:home");

    public bool IsAdmin(long telegramUserId) => options.Value.AdminChatId == telegramUserId;

    /// <returns>Null when the input is not for the panel, or not from the admin.</returns>
    public async Task<BotReply?> TryHandleAsync(DialogState state, BotInput input, CancellationToken cancellationToken)
    {
        if (!IsAdmin(input.TelegramUserId))
        {
            return null;
        }

        if (input.Button is { } button)
        {
            return button.Data.StartsWith(Prefix, StringComparison.Ordinal)
                ? await OnButtonAsync(state, button.Data.Split(':'), cancellationToken)
                : null;
        }

        var text = input.Text.Trim();
        if (text.Split(' ', '@')[0] == "/admin")
        {
            return await HomeAsync(state, cancellationToken);
        }

        return state.Step == DialogStep.BroadcastInput && !text.StartsWith('/')
            ? await PreviewAsync(state, text, cancellationToken)
            : null;
    }

    private async Task<BotReply> OnButtonAsync(DialogState state, string[] parts, CancellationToken cancellationToken)
    {
        var id = Number(parts, 2);
        var page = (int)Math.Clamp(Number(parts, 3), 0, 1_000_000);
        switch (parts[1])
        {
            case "users":
                return await UsersAsync((int)Math.Clamp(id, 0, 1_000_000), cancellationToken);
            case "user":
                return await UserAsync(id, page, cancellationToken);
            case "ban":
                await admin.SetBannedAsync(id, true, cancellationToken);
                return await UserAsync(id, page, cancellationToken);
            case "unban":
                await admin.SetBannedAsync(id, false, cancellationToken);
                return await UserAsync(id, page, cancellationToken);
            case "subs":
                return await RoutesAsync(cancellationToken);
            case "health":
                return Health();
            case "write":
                await store.SaveAsync(state.UserId, DialogStep.BroadcastInput, SearchDraft.Empty, cancellationToken);
                return AskForText("");
            case "send":
                return await broadcasts.StartAsync(id, cancellationToken)
                    ? new BotReply("📢 Xabar yuborilyapti. Tugagach, natijasini yozaman.", [Back])
                    : new BotReply("Bu xabar allaqachon yuborilgan yoki eskirgan.", [Back]);
            default:
                return await HomeAsync(state, cancellationToken);
        }
    }

    private static long Number(string[] parts, int index) =>
        index < parts.Length && long.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0;

    private async Task<BotReply> HomeAsync(DialogState state, CancellationToken cancellationToken)
    {
        // Leaves the broadcast step, so that the next message is not taken for a broadcast.
        await store.SaveAsync(state.UserId, DialogStep.Idle, SearchDraft.Empty, cancellationToken);
        return new BotReply(
            "🛠 Admin panel",
            [new Button("👥 Foydalanuvchilar", "adm:users:0"), new Button("🔔 Obunalar", "adm:subs")],
            [new Button("🩺 Holat", "adm:health"), new Button("📢 Xabar yuborish", "adm:write")]);
    }

    private async Task<BotReply> UsersAsync(int page, CancellationToken cancellationToken)
    {
        var stats = await admin.GetUserStatsAsync(cancellationToken);
        var pages = Math.Max(1, (stats.Total + UsersPerPage - 1) / UsersPerPage);
        page = Math.Min(page, pages - 1);
        var users = await admin.GetUsersAsync(page, UsersPerPage, cancellationToken);

        var turn = new List<Button>();
        if (page > 0)
        {
            turn.Add(new Button("◀️", $"adm:users:{page - 1}"));
        }

        if (page < pages - 1)
        {
            turn.Add(new Button("▶️", $"adm:users:{page + 1}"));
        }

        Button[][] turnRow = turn.Count > 0 ? [[.. turn]] : [];
        return new BotReply(
            $"👥 Foydalanuvchilar: {stats.Total}\nBugun qo'shilgan: {stats.JoinedToday}\nFaol obunasi bor: {stats.WithSubscriptions}\n" +
            $"Botni to'xtatgan: {stats.Unreachable}\nSiz bloklagan: {stats.Banned}\n\nEng yangilari oldin, {page + 1}/{pages}-sahifa:",
            [.. users.Select(u => new[] { new Button(Label(u), $"adm:user:{u.Id}:{page}") }), .. turnRow, [Back]]);
    }

    private static string Label(BotUser user)
    {
        var mark = user.IsBanned ? "🚫 " : user.IsBlocked ? "💤 " : "";
        var username = string.IsNullOrEmpty(user.Name) || user.Username is null ? "" : $" (@{user.Username})";
        return mark + Texts.Shorten(NameOf(user), 40) + username;
    }

    private static string NameOf(BotUser user) =>
        !string.IsNullOrEmpty(user.Name) ? user.Name
        : user.Username is { } username ? $"@{username}"
        : $"ID {user.ChatId}";

    private async Task<BotReply> UserAsync(long id, int page, CancellationToken cancellationToken)
    {
        var toList = new Button("⬅️ Ro'yxatga", $"adm:users:{page}");
        if (await admin.FindUserAsync(id, cancellationToken) is not { } user)
        {
            return new BotReply("Bunday foydalanuvchi yo'q.", [toList]);
        }

        var active = await subscriptions.GetActiveAsync(user.Id, cancellationToken);
        var lines = active.Take(MaxSubscriptionsShown).Select(s => $"• {Texts.Route(s.ToQuery())}");
        var more = active.Count > MaxSubscriptionsShown ? $"\n… va yana {active.Count - MaxSubscriptionsShown} ta" : "";
        var list = active.Count > 0 ? $":\n{string.Join("\n", lines)}{more}" : "";
        var status = user.IsBanned ? "🚫 siz bloklagansiz"
            : user.IsBlocked ? "💤 botni to'xtatgan"
            : "✅ faol";

        var text =
            $"👤 {NameOf(user)}\nUsername: {(user.Username is { } username ? $"@{username}" : "yo'q")}\nChat ID: {user.ChatId}\n" +
            $"Qo'shilgan: {Texts.LocalMoment(user.CreatedAt)}\nHolati: {status}\n\nFaol obunalari: {active.Count}{list}";
        if (IsAdmin(user.TelegramUserId))
        {
            return new BotReply(text + "\n\nBu sizsiz.", [toList]);
        }

        var ban = user.IsBanned
            ? new Button("✅ Blokdan chiqarish", $"adm:unban:{user.Id}:{page}")
            : new Button("🚫 Bloklash", $"adm:ban:{user.Id}:{page}");
        return new BotReply(text, [ban], [toList]);
    }

    private async Task<BotReply> RoutesAsync(CancellationToken cancellationToken)
    {
        var routes = await admin.GetRoutesAsync(cancellationToken);
        if (routes.Count == 0)
        {
            return new BotReply("🔔 Faol obuna yo'q.", [Back]);
        }

        var transports = routes.GroupBy(r => r.Transport).OrderBy(g => g.Key)
            .Select(g => $"{Texts.Transport(g.Key)}: {g.Sum(r => r.Subscriptions)}");
        var top = routes.Take(MaxRoutesShown).Select((r, i) =>
            $"{i + 1}. {Texts.Transport(r.Transport)}: {Catalog.CityName(r.FromCode)} → {Catalog.CityName(r.ToCode)} – {r.Subscriptions} ta");
        return new BotReply(
            $"🔔 Faol obunalar: {routes.Sum(r => r.Subscriptions)}\n{string.Join("\n", transports)}\n\n" +
            $"Ommabop yo'nalishlar:\n{string.Join("\n", top)}",
            [Back]);
    }

    private BotReply Health()
    {
        var cycle = checker.LastCycle;
        var overdue = cycle is not null && timeProvider.GetUtcNow() - cycle.FinishedAt > CycleOverdue;
        var cycleText = cycle is null
            ? "⚪️ Oxirgi tekshiruv: bot yonganidan beri hali tugamagan"
            : $"{(overdue ? "⚠️" : "✅")} Oxirgi tekshiruv: {Texts.LocalMoment(cycle.FinishedAt)}\n" +
              $"    {cycle.Subscriptions} ta obuna, {cycle.Queries} ta yo'nalish va sana";

        return new BotReply(
            $"🩺 Holat ({Texts.LocalMoment(timeProvider.GetUtcNow())})\n\n{cycleText}\n\n" +
            $"Saytlar:\n{string.Join("\n", search.Statuses.Select(Describe))}\n\n" +
            "Sayt faqat kimdir qidirsa yoki obunasi bo'lsa tekshiriladi. Bot qayta yonsa, bu ma'lumot yangidan yig'iladi.",
            [new Button("🔄 Yangilash", "adm:health")],
            [Back]);
    }

    private static string Describe(ProviderStatus status)
    {
        var mark = status switch
        {
            { FailuresInARow: > 0 } => "❌",
            { LastSuccess: not null } => "✅",
            _ => "⚪️",
        };
        var lines = new List<string> { $"{mark} {Texts.Transport(status.Transport)} ({status.Provider})" };
        if (status.FailuresInARow > 0)
        {
            lines.Add($"    ketma-ket xatolar: {status.FailuresInARow}");
        }

        if (status is { LastSuccess: null, LastFailure: null })
        {
            lines.Add("    hali tekshirilmagan");
        }

        if (status.LastSuccess is { } success)
        {
            lines.Add($"    oxirgi javob: {Texts.LocalMoment(success)}");
        }

        if (status.LastFailure is { } failure)
        {
            lines.Add($"    oxirgi xato: {Texts.LocalMoment(failure)}, {Texts.Shorten(status.LastError ?? "", 200)}");
        }

        return string.Join("\n", lines);
    }

    private static BotReply AskForText(string error) => new(
        $"{error}Hammaga yuboriladigan xabarni yozing. Faqat matn, ko'pi bilan {MaxBroadcastLength} belgi. Yuborishdan oldin tasdiqlaysiz.",
        [new Button("⬅️ Bekor qilish", "adm:home")]);

    private async Task<BotReply> PreviewAsync(DialogState state, string text, CancellationToken cancellationToken)
    {
        if (text.Length == 0)
        {
            return AskForText("Bu xabarda matn yo'q.\n\n");
        }

        if (text.Length > MaxBroadcastLength)
        {
            return AskForText($"Xabar juda uzun: {text.Length} belgi.\n\n");
        }

        var recipients = await broadcasts.CountRecipientsAsync(options.Value.AdminChatId, cancellationToken);
        await store.SaveAsync(state.UserId, DialogStep.Idle, SearchDraft.Empty, cancellationToken);
        if (recipients == 0)
        {
            return new BotReply("Sizdan boshqa faol foydalanuvchi yo'q, xabar yuborilmadi.", [Back]);
        }

        var id = await broadcasts.CreateDraftAsync(text, cancellationToken);
        return new BotReply(
            $"Xabar shunday ko'rinadi:\n\n{text}\n\n———\n{recipients} kishiga yuborilsinmi? Yuborilgach, qaytarib bo'lmaydi.",
            [new Button($"✅ {recipients} kishiga yuborish", $"adm:send:{id}")],
            [new Button("✏️ Qayta yozish", "adm:write"), new Button("⬅️ Bekor qilish", "adm:home")]);
    }
}
