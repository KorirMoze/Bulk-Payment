using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Extensions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Services;

/// <summary>
/// The status rules for a <see cref="PayoutBatch"/> (§3.3):
/// <code>
/// Uploaded → Ingesting → Processing → Completed | PartiallyFailed | Failed
/// </code>
/// Any change from a terminal status throws <see cref="DomainException"/>.
/// </summary>
public static class PayoutBatchStateService
{
    public static void StartIngestion(PayoutBatch batch) => Transition(batch, BatchStatus.Uploaded, BatchStatus.Ingesting);

    /// <summary>Ingesting → Processing, recording how many items to expect and their reserved total.</summary>
    public static void CompleteIngestion(PayoutBatch batch, int itemCount, Money total)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (itemCount < 0)
        {
            throw new DomainException("Item count cannot be negative.");
        }

        if (!string.Equals(total.Currency, batch.Currency, StringComparison.Ordinal))
        {
            throw new DomainException($"Currency mismatch: batch is {batch.Currency}, total is {total.Currency}.");
        }

        if (total.Amount < 0m)
        {
            throw new DomainException("Total cannot be negative.");
        }

        Transition(batch, BatchStatus.Ingesting, BatchStatus.Processing);
        batch.ExpectedItemCount = itemCount;
        batch.TotalAmount = total.Amount;
    }

    /// <summary>
    /// Called by the batch finalizer once every item is terminal:
    /// all succeeded → Completed, some failed → PartiallyFailed, all failed → Failed.
    /// </summary>
    public static void Finalize(PayoutBatch batch, int succeeded, int failed, DateTime completedOnUtc)
    {
        EnsureNotTerminal(batch);
        if (batch.Status != BatchStatus.Processing)
        {
            throw new DomainException($"Cannot finalize a batch in status {batch.Status}.");
        }

        if (succeeded < 0 || failed < 0)
        {
            throw new DomainException("Counts cannot be negative.");
        }

        if (succeeded + failed != batch.ExpectedItemCount)
        {
            throw new DomainException(
                $"Cannot finalize: {succeeded} succeeded + {failed} failed != {batch.ExpectedItemCount} expected.");
        }

        batch.Status = (succeeded, failed) switch
        {
            (_, 0) => BatchStatus.Completed,
            (0, _) => BatchStatus.Failed,
            _ => BatchStatus.PartiallyFailed,
        };
        batch.SucceededCount = succeeded;
        batch.FailedCount = failed;
        batch.CompletedOnUtc = completedOnUtc;
    }

    private static void Transition(PayoutBatch batch, BatchStatus from, BatchStatus to)
    {
        EnsureNotTerminal(batch);
        if (batch.Status != from)
        {
            throw new DomainException($"Invalid batch transition {batch.Status} → {to}.");
        }

        batch.Status = to;
    }

    private static void EnsureNotTerminal(PayoutBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Status.IsTerminal())
        {
            throw new DomainException($"Batch {batch.Id} is already {batch.Status}.");
        }
    }
}
