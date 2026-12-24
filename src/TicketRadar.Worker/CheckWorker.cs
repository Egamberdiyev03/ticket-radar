using Microsoft.Extensions.Options;
using TicketRadar.Infrastructure.Checking;

namespace TicketRadar.Worker;

/// <summary>Runs polling cycles one after another; a failed cycle does not prevent the next.</summary>
internal sealed class CheckWorker(
    SubscriptionChecker checker, IOptions<PollingOptions> options, TimeProvider timeProvider, ILogger<CheckWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.Interval, timeProvider);
        do
        {
            try
            {
                await checker.RunCycleAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "Polling cycle failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
