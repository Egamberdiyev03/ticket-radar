using Microsoft.Extensions.Options;
using Telegram.Bot;
using TicketRadar.Core.Notifications;
using TicketRadar.Infrastructure;
using TicketRadar.Worker.Bot;

namespace TicketRadar.Worker;

public static class BotServices
{
    public static IServiceCollection AddBot(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<TelegramOptions>(configuration, TelegramOptions.Section);

        // No IHttpClientFactory here: it logs request URLs, and Telegram URLs contain the token.
        services.AddSingleton<ITelegramBotClient>(provider =>
            new TelegramBotClient(provider.GetRequiredService<IOptions<TelegramOptions>>().Value.BotToken));

        services.AddSingleton<IBotMessenger, TelegramMessenger>();
        services.AddSingleton<IOfferNotifier, OfferNotifier>();
        services.AddSingleton<DialogStore>();
        services.AddSingleton<AdminPanel>();
        services.AddSingleton<BotDialog>();
        services.AddSingleton<BroadcastSender>();
        services.AddHostedService<BotWorker>();
        services.AddHostedService<CheckWorker>();
        services.AddHostedService<BroadcastWorker>();
        services.AddHostedService<UserNameWorker>();
        return services;
    }
}
