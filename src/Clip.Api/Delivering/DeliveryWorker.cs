using Clip.Api.Diagnostic;

namespace Clip.Api.Delivering;

/// <summary>
/// Runs the <see cref="DeliveryPump"/> for as long as the API is up.
/// </summary>
/// <remarks>
/// While there is work the loop goes straight from one batch to the next. When a pass finds
/// nothing due it rests for the poll interval, and on each rest it also looks for deliveries
/// a stopped worker left behind. An error - Postgres restarting, say - is logged and the loop
/// carries on after the same rest, so the worker outlives whatever it depends on.
/// </remarks>
public sealed class DeliveryWorker(
    DeliveryPump pump,
    WorkerSettings settings,
    WorkerSignal signal,
    WorkerHeartbeat heartbeat,
    TimeProvider clock,
    ILogger<DeliveryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Delivery worker {Worker} started: batches of {Batch}, {Concurrency} at a time.",
            pump.Name, settings.BatchSize, settings.Concurrency);

        var rest = TimeSpan.FromSeconds(settings.PollSeconds);
        var nextSweep = clock.GetUtcNow();

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Recorded first, so the readiness check can tell a worker that is going
                // round from one that has stopped.
                heartbeat.Beat(clock.GetUtcNow().UtcDateTime);

                await pump.ReleaseStaleAsync(stoppingToken);
                await pump.AbandonOpenAsync(stoppingToken);

                // Housekeeping is not urgent: a little, once an hour, so it never competes
                // with sending.
                if (clock.GetUtcNow() >= nextSweep)
                {
                    await pump.SweepAsync(stoppingToken);
                    nextSweep = clock.GetUtcNow().AddHours(1);
                }

                while (await pump.RunOnceAsync(stoppingToken) > 0)
                    heartbeat.Beat(clock.GetUtcNow().UtcDateTime);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The delivery worker hit an error and will try again.");
            }

            try
            {
                // Ends early when a request reports that something has just become due.
                await signal.WaitAsync(rest, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        logger.LogInformation("Delivery worker {Worker} stopped.", pump.Name);
    }
}
