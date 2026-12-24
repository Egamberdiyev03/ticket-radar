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
                $"🔔 {(offers.All(o => o.SeatsAvailable is null) ? "Narx" : "Joy")} topildi!\n{Texts.Route(subscription.ToQuery())}\nFiltr: {Texts.Filters(subscription.ToFilter())}\n\n{Texts.Offers(offers)}",
                [new Button("❌ Obunani o'chirish", BotDialog.CancelSubscription(subscription.Id))]),
            cancellationToken);

    public Task NotifyOutageAsync(Subscription subscription, bool recovered, CancellationToken cancellationToken) =>
        messenger.SendAsync(
            subscription.User.ChatId,
            new BotReply(
                recovered
                    ? $"✅ Tekshirish yana ishlayapti.\n{Texts.Route(subscription.ToQuery())}"
                    : $"⚠️ Sayt hozir javob bermayapti, bu yo'nalishni tekshira olmayapman.\n{Texts.Route(subscription.ToQuery())}\n\nQayta urinib turaman, tiklansa yozaman. Shoshilinch bo'lsa, saytni o'zingiz oching."),
            cancellationToken);
}
