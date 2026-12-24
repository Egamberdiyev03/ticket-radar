using TicketRadar.Infrastructure.Admin;
using TicketRadar.Worker.Bot;

namespace TicketRadar.Worker;

/// <summary>Sends broadcasts in the background; one cut off by a restart continues at startup.</summary>
internal sealed class BroadcastWorker(
    BroadcastSender sender, BroadcastService broadcasts, TimeProvider timeProvider, ILogger<BroadcastWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await sender.SendPendingAsync(stoppingToken);
                await broadcasts.WaitForStartAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Sending broadcasts failed, retrying");
                await Task.Delay(RetryDelay, timeProvider, stoppingToken);
            }
        }
    }
}
