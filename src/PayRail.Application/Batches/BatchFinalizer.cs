using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;

namespace PayRail.Application.Batches;

/// <summary>
/// Counts item statuses and finalizes a <c>Processing</c> batch once every item is terminal (§3.3).
/// Item consumers never touch the batch row, so there is no hot row to fight over. Runs in the batch's tenant scope.
/// </summary>
public sealed class BatchFinalizer(
    IPayoutBatchRepository batches,
    IPayoutItemRepository items,
    IPayoutBatchStatusChangeRepository statusChanges,
    IPayoutBatchStatusChangeFactory statusChangeFactory,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<BatchFinalizer> logger)
{
    public Task<bool> TryFinalizeAsync(Guid batchId, CancellationToken cancellationToken) =>
        ConcurrencyRetry.ExecuteAsync(unitOfWork, logger, nameof(BatchFinalizer), async ct =>
        {
            var batch = await batches.GetAsync(batchId, ct);
            if (batch is not { Status: BatchStatus.Processing })
            {
                return false;
            }

            var counts = await items.CountByStatusAsync(batchId, ct);
            var succeeded = counts.GetValueOrDefault(PayoutStatus.Succeeded);
            var failed = counts.GetValueOrDefault(PayoutStatus.Failed);
            if (succeeded + failed != batch.ExpectedItemCount)
            {
                return false;
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            PayoutBatchStateService.Finalize(batch, succeeded, failed, now);
            statusChanges.Add(statusChangeFactory.Record(
                batch,
                BatchStatus.Processing,
                FormattableString.Invariant($"{succeeded} succeeded, {failed} failed"),
                now));
            await unitOfWork.SaveChangesAsync(ct);
            unitOfWork.ClearChanges();
            logger.LogInformation("Batch {BatchId} finalized as {Status}: {Succeeded} succeeded, {Failed} failed", batchId, batch.Status, succeeded, failed);
            return true;
        }, cancellationToken);
}
