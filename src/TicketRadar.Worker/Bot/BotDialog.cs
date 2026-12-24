using System.Globalization;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Search;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Subscriptions;

namespace TicketRadar.Worker.Bot;

/// <summary>A text message, or a button press when <paramref name="Button"/> is set.</summary>
public sealed record BotInput(
    long TelegramUserId, long ChatId, string Text, ButtonPress? Button = null, string? Name = null, string? Username = null);

public sealed record ButtonPress(string CallbackId, string Data, int? MessageId);

/// <summary>
/// The conversation: transport → from → to → date → optional filters → search or subscribe.
/// Button data comes from the client, so every value is checked against the catalog.
/// </summary>
public sealed class BotDialog(
    DialogStore store,
    SubscriptionService subscriptions,
    TicketSearchService search,
    AdminPanel admin,
    IBotMessenger messenger,
    TimeProvider timeProvider)
{
    private const int DateButtonDays = 9;
    private const int MaxDaysAhead = 365;
    private const string Any = "any";
    private const string BackLabel = "⬅️ Ortga";

    private static readonly Button NewSearch = new("🔍 Yangi qidiruv", "menu:search");
    private static readonly Button MySubscriptions = new("📋 Obunalarim", "menu:subs");
    private static readonly Button Subscribe = new("🔔 Obuna bo'lish", "go:subscribe");
    private static readonly Button Home = new(BackLabel, "menu:home");
    private static readonly Button BackToFilters = new(BackLabel, "f:back");

    private static readonly BotReply Welcome = new(
        "Salom! Men temir yo'l, avia va avtobus chiptalarini kuzataman va joy (aviada narx) chiqsa xabar beraman. " +
        "Chipta sotib olmayman.\n\n/search – qidirish yoki obuna\n/subscriptions – obunalarim\n/cancel – bekor qilish\n\n" +
        "Bot Telegram'dagi ism-familiyangiz, username va chat ID'ingizni saqlaydi. Telefon raqamingiz so'ralmaydi.",
        [NewSearch, MySubscriptions]);

    private static readonly BotReply Stale = new("Bu tugma eskirgan. Qidiruvni qaytadan boshlang.", [NewSearch]);

    private static readonly BotReply Banned = new("Botdan foydalanishingiz cheklangan.");

    public static string CancelSubscription(long id) => $"sub:{id}";

    public async Task HandleAsync(BotInput input, CancellationToken cancellationToken)
    {
        if (input.Button is { } pressed)
        {
            await messenger.AnswerButtonAsync(pressed.CallbackId, cancellationToken);
        }

        var state = await store.LoadAsync(input, cancellationToken);
        if (state.User.IsBanned && !admin.IsAdmin(input.TelegramUserId))
        {
            await messenger.SendAsync(input.ChatId, Banned, cancellationToken);
            return;
        }

        var reply = await admin.TryHandleAsync(state, input, cancellationToken)
            ?? (input.Button is { } button
                ? await OnButtonAsync(state, button.Data, cancellationToken)
                : await OnTextAsync(state, input, cancellationToken));

        // Notifications stay in the chat; every other screen is replaced in place.
        if (input.Button is { MessageId: { } messageId } && !input.Button.Data.StartsWith("sub:", StringComparison.Ordinal))
        {
            await messenger.EditAsync(input.ChatId, messageId, reply, cancellationToken);
        }
        else
        {
            await messenger.SendAsync(input.ChatId, reply, cancellationToken);
        }
    }

    private async Task<BotReply> OnTextAsync(DialogState state, BotInput input, CancellationToken cancellationToken)
    {
        var text = input.Text.Trim();

        // In menus Telegram may send "/search@bot_name".
        switch (text.Split(' ', '@')[0])
        {
            case "/start":
            case "/help":
                await store.SaveAsync(state.UserId, DialogStep.Idle, SearchDraft.Empty, cancellationToken);
                return Welcome;
            case "/search":
                return await GoToAsync(state, DialogStep.Transport, SearchDraft.Empty, cancellationToken);
            case "/id":
                return new BotReply($"Chat ID'ingiz: {input.ChatId}");
            case "/subscriptions":
                return await SubscriptionListAsync(state.UserId, cancellationToken);
            case "/cancel":
                await store.SaveAsync(state.UserId, DialogStep.Idle, SearchDraft.Empty, cancellationToken);
                return new BotReply("Bekor qilindi.", [NewSearch, MySubscriptions]);
        }

        var draft = state.Draft;
        switch (state.Step)
        {
            case DialogStep.Date:
                return await SetDateAsync(state, InputParser.Date(text, Today), cancellationToken);
            case DialogStep.TimeInput:
                return InputParser.TimeRange(text) is { } range
                    ? await GoToAsync(state, DialogStep.Filters, draft with { TimeFrom = range.From, TimeTo = range.To }, cancellationToken)
                    : WithError("Vaqt oralig'ini tushunmadim.", Screen(state.Step, draft));
            case DialogStep.PriceInput:
                return InputParser.Price(text) is { } price
                    ? await GoToAsync(state, DialogStep.Filters, draft with { MaxPrice = price }, cancellationToken)
                    : WithError("Narxni tushunmadim.", Screen(state.Step, draft));
            case DialogStep.Idle:
                return Welcome;
            default:
                return WithError("Tugmalardan birini tanlang.", Screen(state.Step, draft));
        }
    }

    private async Task<BotReply> OnButtonAsync(DialogState state, string data, CancellationToken cancellationToken)
    {
        var (kind, value) = data.Split(':', 2) is [var k, var v] ? (k, v) : (data, "");
        var draft = state.Draft;
        bool IsOffered(string code, DialogStep step) => state.Step == step && CitiesAt(step, draft).Exists(c => c.Code == code);
        var inFilters = state.Step is DialogStep.Filters or DialogStep.TimeInput or DialogStep.PriceInput;

        switch (kind)
        {
            case "menu" when value == "search":
                return await GoToAsync(state, DialogStep.Transport, SearchDraft.Empty, cancellationToken);
            case "menu" when value == "home":
                await store.SaveAsync(state.UserId, DialogStep.Idle, SearchDraft.Empty, cancellationToken);
                return Welcome;
            case "menu" when value == "subs":
                return await SubscriptionListAsync(state.UserId, cancellationToken);
            case "sub" when long.TryParse(value, CultureInfo.InvariantCulture, out var id):
                var cancelled = await subscriptions.CancelAsync(state.UserId, id, cancellationToken);
                var list = await SubscriptionListAsync(state.UserId, cancellationToken);
                return list with { Text = (cancelled ? "Obuna o'chirildi." : "Bu obuna allaqachon yopilgan.") + "\n\n" + list.Text };

            // The button names its own screen, so a second tap on an old one does not go back twice.
            case "back" when value == state.Step.ToString() && Previous(state.Step) is { } previous:
                return await GoToAsync(state, previous, draft, cancellationToken);

            case "transport" when state.Step == DialogStep.Transport
                && Enum.TryParse<TransportType>(value, out var transport) && Enum.IsDefined(transport):
                // After going back, filters of another transport (its fare classes, prices) no longer make sense.
                var kept = draft.Transport == transport ? draft : new SearchDraft { Transport = transport };
                return await GoToAsync(state, DialogStep.From, kept, cancellationToken);
            case "region" when state.Step is DialogStep.From or DialogStep.To && int.TryParse(value, CultureInfo.InvariantCulture, out var region):
                return CityScreen(state.Step, draft, region);
            case "region" when state.Step is DialogStep.From or DialogStep.To:
                return Screen(state.Step, draft);
            case "from" when IsOffered(value, DialogStep.From):
                return await GoToAsync(state, DialogStep.To, draft with { FromCode = value }, cancellationToken);
            case "to" when IsOffered(value, DialogStep.To):
                return await GoToAsync(state, DialogStep.Date, draft with { ToCode = value }, cancellationToken);
            case "date" when state.Step == DialogStep.Date:
                return await SetDateAsync(state, InputParser.Date(value, Today), cancellationToken);

            case "f" when inFilters && value == "time":
                return await GoToAsync(state, DialogStep.TimeInput, draft, cancellationToken);
            case "f" when inFilters && value == "price":
                return await GoToAsync(state, DialogStep.PriceInput, draft, cancellationToken);
            case "f" when inFilters && value == "class":
                return FareClassScreen(draft);
            case "f" when inFilters && value == "back":
                return await GoToAsync(state, DialogStep.Filters, draft, cancellationToken);

            case "time" when inFilters && value == Any:
                return await GoToAsync(state, DialogStep.Filters, draft with { TimeFrom = null, TimeTo = null }, cancellationToken);
            case "time" when inFilters && InputParser.TimeRange(value) is { } range:
                return await GoToAsync(state, DialogStep.Filters, draft with { TimeFrom = range.From, TimeTo = range.To }, cancellationToken);
            case "price" when inFilters && value == Any:
                return await GoToAsync(state, DialogStep.Filters, draft with { MaxPrice = null }, cancellationToken);
            case "class" when inFilters && value == Any:
                return await GoToAsync(state, DialogStep.Filters, draft with { FareClass = null }, cancellationToken);
            case "class" when inFilters && Catalog.FareClassesFor(draft.Transport!.Value).Contains(value):
                return await GoToAsync(state, DialogStep.Filters, draft with { FareClass = value }, cancellationToken);

            // A draft can be days old, so its date is checked again.
            case "go" when inFilters && draft.Date < Today:
                return WithError("Bu sana o'tib ketgan.", await GoToAsync(state, DialogStep.Date, draft, cancellationToken));
            case "go" when inFilters && value == "search":
                return await SearchAsync(draft, cancellationToken);
            case "go" when inFilters && value == "subscribe":
                return await SubscribeAsync(state, cancellationToken);

            default:
                return Stale;
        }
    }

    private static DialogStep? Previous(DialogStep step) => step switch
    {
        DialogStep.From => DialogStep.Transport,
        DialogStep.To => DialogStep.From,
        DialogStep.Date => DialogStep.To,
        DialogStep.Filters => DialogStep.Date,
        _ => null,
    };

    private static Button[] BackRow(DialogStep step) => [new Button(BackLabel, $"back:{step}")];

    private DateOnly Today => LocalClock.Today(timeProvider);

    /// <summary>The cities a user may choose at the "from" or "to" step.</summary>
    private List<City> CitiesAt(DialogStep step, SearchDraft draft) =>
        [.. search.CitiesFor(draft.Transport!.Value)
            .Where(c => step == DialogStep.From ? c.IsOrigin : c.IsDestination && c.Code != draft.FromCode)];

    private async Task<BotReply> GoToAsync(
        DialogState state, DialogStep step, SearchDraft draft, CancellationToken cancellationToken)
    {
        await store.SaveAsync(state.UserId, step, draft, cancellationToken);
        return Screen(step, draft);
    }

    private async Task<BotReply> SetDateAsync(DialogState state, DateOnly? date, CancellationToken cancellationToken)
    {
        if (date is null)
        {
            return WithError("Sanani tushunmadim.", Screen(DialogStep.Date, state.Draft));
        }

        if (date < Today || date > Today.AddDays(MaxDaysAhead))
        {
            return WithError("Sana bugundan bir yilgacha bo'lishi kerak.", Screen(DialogStep.Date, state.Draft));
        }

        return await GoToAsync(state, DialogStep.Filters, state.Draft with { Date = date }, cancellationToken);
    }

    private async Task<BotReply> SearchAsync(SearchDraft draft, CancellationToken cancellationToken)
    {
        if (!draft.TryGetQuery(out var query))
        {
            return Stale;
        }

        var filter = draft.ToFilter();
        var results = await search.SearchAsync(query, cancellationToken);
        var offers = results.SelectMany(r => r.Offers ?? [])
            .Where(filter.Matches)
            .OrderBy(o => o.Departure).ThenBy(o => o.Price)
            .ToList();
        var failed = results.Count(r => r.Failed);

        string body;
        if (offers.Count > 0)
        {
            body = Texts.Offers(offers);
        }
        else if (failed > 0)
        {
            body = "Hozircha natija yo'q.";
        }
        else
        {
            body = $"Mos {Texts.Awaited(query.Transport)} topilmadi. Obuna bo'lsangiz, chiqishi bilan xabar beraman.";
        }

        var warning = failed > 0 ? "\n\n⚠️ Ayrim manbalar javob bermadi, natija to'liq bo'lmasligi mumkin." : "";
        return new BotReply(
            $"{Texts.Route(query)}\nFiltr: {Texts.Filters(filter)}\n\n{body}{warning}",
            [Subscribe],
            [BackToFilters, NewSearch]);
    }

    private async Task<BotReply> SubscribeAsync(DialogState state, CancellationToken cancellationToken)
    {
        if (!state.Draft.TryGetQuery(out var query))
        {
            return Stale;
        }

        switch (await subscriptions.SubscribeAsync(state.UserId, state.Draft, cancellationToken))
        {
            case SubscribeResult.LimitReached:
                return new BotReply("Obunalar soni chegaraga yetdi. Avval keraksizini o'chiring.", [MySubscriptions], [BackToFilters]);
            case SubscribeResult.AlreadyExists:
                return new BotReply("Bunday obuna allaqachon bor.", [NewSearch, MySubscriptions], [BackToFilters]);
            default:
                await store.SaveAsync(state.UserId, DialogStep.Idle, SearchDraft.Empty, cancellationToken);
                return new BotReply(
                    $"✅ Obuna yoqildi. Mos {Texts.Awaited(query.Transport)} chiqsa xabar beraman.\n\n{Texts.Route(query)}\nFiltr: {Texts.Filters(state.Draft.ToFilter())}",
                    [NewSearch, MySubscriptions]);
        }
    }

    private async Task<BotReply> SubscriptionListAsync(long userId, CancellationToken cancellationToken)
    {
        var active = await subscriptions.GetActiveAsync(userId, cancellationToken);
        if (active.Count == 0)
        {
            return new BotReply("Faol obuna yo'q.", [NewSearch], [Home]);
        }

        var lines = active.Select((s, i) => $"{i + 1}. {Texts.Route(s.ToQuery())}\n    {Texts.Filters(s.ToFilter())}");
        var buttons = active.Select((s, i) => new Button($"❌ {i + 1}-ni o'chirish", CancelSubscription(s.Id)));
        return new BotReply("Faol obunalar:\n\n" + string.Join("\n", lines), [.. buttons.Chunk(2), [NewSearch], [Home]]);
    }

    private BotReply Screen(DialogStep step, SearchDraft draft) => step switch
    {
        DialogStep.Transport => new BotReply(
            "Transport turini tanlang:",
            [.. Enum.GetValues<TransportType>().Where(t => search.CitiesFor(t).Count > 0).Select(t => new[] { new Button(Texts.Transport(t), $"transport:{t}") }), [Home]]),
        DialogStep.From or DialogStep.To => CityScreen(step, draft, region: null),
        DialogStep.Date => new BotReply(
            "Sanani tanlang yoki yozing (masalan, 31.12.2026):",
            [.. Enumerable.Range(0, DateButtonDays)
                .Select(Today.AddDays)
                .Select(d => new Button(d.ToString("dd.MM", CultureInfo.InvariantCulture), $"date:{d:yyyy-MM-dd}"))
                .Chunk(3), BackRow(step)]),
        DialogStep.Filters when draft.TryGetQuery(out var query) => new BotReply(
            $"{Texts.Route(query)}\nFiltr: {Texts.Filters(draft.ToFilter())}\n\nFiltrlar ixtiyoriy.",
            FilterButtons(query.Transport),
            [new Button("🔍 Hozir qidirish", "go:search")],
            [Subscribe],
            BackRow(step)),
        DialogStep.TimeInput => new BotReply(
            "Jo'nash vaqtini tanlang yoki yozing (masalan, 08:00-14:30):",
            [new Button("00:00–05:59", "time:00:00-05:59"), new Button("06:00–11:59", "time:06:00-11:59")],
            [new Button("12:00–17:59", "time:12:00-17:59"), new Button("18:00–23:59", "time:18:00-23:59")],
            [new Button("Farqi yo'q", $"time:{Any}"), BackToFilters]),
        DialogStep.PriceInput => new BotReply(
            "Eng yuqori narxni so'mda yozing (masalan, 250 000):",
            [new Button("Farqi yo'q", $"price:{Any}"), BackToFilters]),
        _ => Welcome,
    };

    private static Button[] FilterButtons(TransportType transport) =>
    [
        new("🕐 Vaqt", "f:time"),
        .. Catalog.FareClassesFor(transport).Count > 1 ? [new Button("💺 Klass", "f:class")] : Array.Empty<Button>(),
        new("💰 Narx", "f:price"),
    ];

    private static BotReply FareClassScreen(SearchDraft draft) => new(
        "Klassni tanlang:",
        [.. Catalog.FareClassesFor(draft.Transport!.Value).Select(c => new[] { new Button(c, $"class:{c}") }),
            [new Button("Farqi yo'q", $"class:{Any}"), BackToFilters]]);

    /// <summary>Lists cities, or first their regions when the transport has them.</summary>
    /// <param name="region">Index of the opened region; null shows all regions.</param>
    private BotReply CityScreen(DialogStep step, SearchDraft draft, int? region)
    {
        var kind = step == DialogStep.From ? "from" : "to";
        var question = step == DialogStep.From ? "Qayerdan?" : $"{Catalog.CityName(draft.FromCode!)} → qayerga?";
        Button CityButton(City city) => new(city.Name, $"{kind}:{city.Code}");

        var cities = CitiesAt(step, draft);
        if (cities.TrueForAll(c => c.Region is null))
        {
            return new BotReply(question, [.. cities.Select(CityButton).Chunk(3), BackRow(step)]);
        }

        var regions = cities.GroupBy(c => c.Region).ToList();
        if (region is { } index && index >= 0 && index < regions.Count)
        {
            return new BotReply(
                $"{question}\n{regions[index].Key}:",
                [.. regions[index].Select(CityButton).Chunk(3), [new Button(BackLabel, "region:all")]]);
        }

        // A region with one stop needs no extra screen.
        return new BotReply(
            question,
            [.. regions.Select((r, i) => r.Count() == 1 ? CityButton(r.First()) : new Button(r.Key!, $"region:{i}")).Chunk(2), BackRow(step)]);
    }

    private static BotReply WithError(string error, BotReply screen) => screen with { Text = $"{error}\n\n{screen.Text}" };
}
