using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TicketRadar.Core.Entities;
using TicketRadar.Core.Notifications;
using TicketRadar.Core.Providers;
using TicketRadar.Infrastructure.Admin;
using TicketRadar.Infrastructure.Checking;
using TicketRadar.Infrastructure.Subscriptions;
using TicketRadar.Worker.Bot;

namespace TicketRadar.IntegrationTests;

/// <summary>Wires the dialog and its admin panel the way the host does.</summary>
internal sealed class AdminBot
{
    public AdminBot(
        TestDatabase db, TicketSearchService search, IBotMessenger messenger, TimeProvider time, long? adminChatId = null, int maxPerUser = 10)
    {
        var telegram = Options.Create(new TelegramOptions { AdminChatId = adminChatId });
        var store = new DialogStore(db, time);
        Subscriptions = new SubscriptionService(db, Options.Create(new SubscriptionOptions { MaxPerUser = maxPerUser }), time);
        Checker = new SubscriptionChecker(
            db, Subscriptions, search, new SilentNotifier(), Options.Create(new PollingOptions()), time,
            NullLogger<SubscriptionChecker>.Instance);
        var broadcasts = new BroadcastService(db, time);
        var panel = new AdminPanel(new AdminService(db, time), broadcasts, Subscriptions, search, Checker, store, telegram, time);
        Dialog = new BotDialog(store, Subscriptions, search, panel, messenger, time);
        Sender = new BroadcastSender(broadcasts, messenger, telegram, TimeProvider.System, NullLogger<BroadcastSender>.Instance);
    }

    public BotDialog Dialog { get; }
    public SubscriptionService Subscriptions { get; }
    public SubscriptionChecker Checker { get; }
    public BroadcastSender Sender { get; }

    private sealed class SilentNotifier : IOfferNotifier
    {
        public Task NotifyAsync(Subscription subscription, IReadOnlyList<TicketOffer> offers, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task NotifyOutageAsync(Subscription subscription, bool recovered, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
