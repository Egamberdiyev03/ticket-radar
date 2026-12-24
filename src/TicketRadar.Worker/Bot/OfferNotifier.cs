using TicketRadar.Core.Entities;
using TicketRadar.Core.Notifications;
using TicketRadar.Core.Providers;

namespace TicketRadar.Worker.Bot;

internal sealed class OfferNotifier(IBotMessenger messenger) : IOfferNotifier
{
    public Task NotifyAsync(
        Subscription subscription, IReadOnlyList<TicketOffer> offers, CancellationToken cancellationToken) =>
        messenger.SendAsync(
            subscription.User.ChatId,
            new BotReply(
                $"🔔 Joy topildi!\n{Texts.Route(subscription.ToQuery())}\nFiltr: {Texts.Filters(subscription.ToFilter())}\n\n{Texts.Offers(offers)}",
                [new Button("❌ Obunani o'chirish", BotDialog.CancelSubscription(subscription.Id))]),
            cancellationToken);
}
