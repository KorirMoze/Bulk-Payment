using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Operations;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Providers;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Reconciliation;

public enum ReconciliationOutcome
{
    Skipped,
    Succeeded,
    Failed,
    StillPending,
    EscalatedForManualReview,
}

/// <summary>
/// Resolves a payout stuck in <c>Processing</c> (§4.3): asks the provider for the status and stages the matching
/// succeeded/failed event. If the provider still cannot tell after <see cref="ReconciliationOptions.MaxAge"/>, it
/// raises an alert. It never fails an item on its own. Runs in the item's tenant scope.
/// </summary>
public sealed class PayoutReconciliationService(
    IPayoutItemRepository items,
    IPayoutBatchRepository batches,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    IPayoutProviderAdapter provider,
    IOperationalAlerts alerts,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<PayoutReconciliationService> logger)
{
    public async Task<ReconciliationOutcome> ReconcileAsync(Guid payoutItemId, CancellationToken cancellationToken)
    {
        var item = await items.GetAsync(payoutItemId, cancellationToken);
        unitOfWork.ClearChanges();
        if (item is not { Status: PayoutStatus.Processing })
        {
            return ReconciliationOutcome.Skipped;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var age = now - item.UpdatedOnUtc;

        ProviderStatusResult status;
        try
        {
            status = await provider.GetStatusAsync(item.Id, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Status query for payout {PayoutItemId} failed", item.Id);
            status = ProviderStatusResult.Unknown(ex.GetType().Name);
        }

        var batch = await batches.GetAsync(item.BatchId, cancellationToken);
        unitOfWork.ClearChanges();
        var correlationId = batch?.CorrelationId ?? item.BatchId;

        switch (status.State)
        {
            case ProviderPayoutState.Succeeded:
                await StageAsync(new PayoutItemSucceededEvent(
                    DeterministicId.ForPayoutSucceeded(item.Id), correlationId, now, item.TenantId, item.Id,
                    status.ProviderReference ?? item.ProviderReference ?? item.Id.ToString("N")), cancellationToken);
                logger.LogInformation("Reconciled payout {PayoutItemId} as succeeded after {Age}", item.Id, age);
                return ReconciliationOutcome.Succeeded;

            case ProviderPayoutState.Failed:
                await StageAsync(new PayoutItemFailedEvent(
                    DeterministicId.ForPayoutFailed(item.Id), correlationId, now, item.TenantId, item.Id,
                    status.FailureCode ?? FailureCodes.ProviderRejected, status.FailureReason ?? "Provider reports the payout failed."), cancellationToken);
                logger.LogInformation("Reconciled payout {PayoutItemId} as failed ({FailureCode})", item.Id, status.FailureCode);
                return ReconciliationOutcome.Failed;

            default:
                // Pending, NotFound or Unknown: do nothing to the money.
                // TODO(decision): NotFound after a crash between MarkProcessing and the provider call could be resolved by
                // re-sending with the same idempotency key; until confirmed, it escalates like any unresolved item.
                if (age >= options.Value.MaxAge)
                {
                    alerts.PayoutNeedsManualReview(item.TenantId, item.Id, age, $"Provider status {status.State} after {age:g}");
                    return ReconciliationOutcome.EscalatedForManualReview;
                }

                logger.LogInformation("Payout {PayoutItemId} still unresolved ({State}) after {Age}", item.Id, status.State, age);
                return ReconciliationOutcome.StillPending;
        }
    }

    private async Task StageAsync(ITenantScopedEvent integrationEvent, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        outbox.Add(integrationEvent);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            logger.LogInformation("Event {EventId} already staged (webhook or earlier run)", integrationEvent.EventId);
        }
        finally
        {
            unitOfWork.ClearChanges();
        }
    }
}
