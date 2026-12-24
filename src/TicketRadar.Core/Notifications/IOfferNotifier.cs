using TicketRadar.Core.Entities;
using TicketRadar.Core.Providers;

namespace TicketRadar.Core.Notifications;

public interface IOfferNotifier
{
    /// <exception cref="RecipientUnavailableException">The user blocked the bot or the chat is gone.</exception>
    Task NotifyAsync(Subscription subscription, IReadOnlyList<TicketOffer> offers, CancellationToken cancellationToken);

    /// <summary>Tells the user that the route cannot be checked for now, or that checking works again.</summary>
    /// <exception cref="RecipientUnavailableException">The user blocked the bot or the chat is gone.</exception>
    Task NotifyOutageAsync(Subscription subscription, bool recovered, CancellationToken cancellationToken);
}

public sealed class RecipientUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
