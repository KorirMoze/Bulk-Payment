using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Reconciliation;
using PayRail.Infrastructure.Observability;
using PayRail.Application.Tenancy;

namespace PayRail.Worker.Services;

/// <summary>
/// One reconciliation pass: find payouts stuck in <c>Processing</c> for longer than
/// <c>Reconciliation:StuckThreshold</c> and ask the provider what happened to each (§4.3).
/// <list type="bullet">
/// <item>A clear answer stages the succeeded or failed event.</item>
/// <item>Still unknown after <c>Reconciliation:MaxAge</c> → an alert for a person. An item is never failed on a
/// guess, because the money may already have gone out.</item>
/// </list>
/// The per-item rules live in <see cref="PayoutReconciliationService"/> (Application).
/// </summary>
public sealed class PayoutReconciliationWorkerService(
    IServiceScopeFactory scopeFactory,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<PayoutReconciliationWorkerService> logger) : IPayoutReconciliationWorkerService
{
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        foreach (var item in await FindStuckPayoutsAsync(cancellationToken))
        {
            await ReconcileAsync(item, cancellationToken);
        }
    }

    private async Task<IReadOnlyList<StuckPayoutItem>> FindStuckPayoutsAsync(CancellationToken cancellationToken)
    {
        var stuckSince = timeProvider.GetUtcNow().UtcDateTime - options.Value.StuckThreshold;
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope(); // look across all tenants
        return await scope.ServiceProvider.GetRequiredService<IPayoutItemRepository>()
            .ListProcessingUpdatedBeforeAsync(stuckSince, options.Value.ItemsPerPoll, cancellationToken);
    }

    private async Task ReconcileAsync(StuckPayoutItem item, CancellationToken cancellationToken)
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
            logger.LogError(ex, "Reconciling payout {PayoutItemId} failed; it will be checked again on the next pass", item.Id);
        }
    }
}
