using PayRail.Worker.Services;

namespace PayRail.Worker.Workers;

/// <summary>
/// The "when" of a background job: runs its <typeparamref name="TService"/> once at startup, then every
/// <see cref="PollInterval"/>, until the process stops.
/// <list type="bullet">
/// <item>Disabled in configuration → logs that and does nothing.</item>
/// <item>A failed pass is logged and tried again on the next tick. It never stops the worker.</item>
/// </list>
/// Subclasses only say which service to run and where their settings come from.
/// </summary>
public abstract class PollingWorker<TService>(TService service, TimeProvider timeProvider, ILogger logger) : BackgroundService
    where TService : IWorkerService
{
    protected abstract bool Enabled { get; }

    protected abstract TimeSpan PollInterval { get; }

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var name = GetType().Name;
        if (!Enabled)
        {
            logger.LogInformation("{Worker} is disabled in configuration", name);
            return;
        }

        logger.LogInformation("{Worker} started, running every {PollInterval}", name, PollInterval);
        using var timer = new PeriodicTimer(PollInterval, timeProvider);
        try
        {
            do
            {
                try
                {
                    await service.RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "{Worker} pass failed; trying again in {PollInterval}", name, PollInterval);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}
