using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Reconciliation;
using PayRail.Infrastructure.Observability;

namespace PayRail.Worker.Jobs;

/// <summary>
/// Follows up on payouts whose outcome is unclear (§4.3). On each poll it finds items stuck in <c>Processing</c>
/// longer than <c>Reconciliation:StuckThreshold</c> and asks the provider what happened. A clear answer stages the
/// succeeded or failed event. Anything still unknown after <c>Reconciliation:MaxAge</c> raises an alert for a human.
/// It never fails an item on a guess.
/// </summary>
internal sealed class PayoutReconciliationJob(
    IServiceScopeFactory scopeFactory,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<PayoutReconciliationJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.PollInterval, timeProvider);
        try
        {
            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Reconciliation cycle failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    internal async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<StuckPayoutItem> stuck;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope();
            var threshold = timeProvider.GetUtcNow().UtcDateTime - options.Value.StuckThreshold;
            stuck = await scope.ServiceProvider.GetRequiredService<IPayoutItemRepository>()
                .ListProcessingUpdatedBeforeAsync(threshold, options.Value.ItemsPerPoll, cancellationToken);
        }

        foreach (var item in stuck)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(item.TenantId);
            try
            {
                var outcome = await scope.ServiceProvider.GetRequiredService<PayoutReconciliationService>().ReconcileAsync(item.Id, cancellationToken);
                PayRailTelemetry.PayoutsReconciled.Add(1, new KeyValuePair<string, object?>("outcome", outcome.ToString()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Reconciling payout {PayoutItemId} failed", item.Id);
            }
        }

        return stuck.Count;
    }
}
