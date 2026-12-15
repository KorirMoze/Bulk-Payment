using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Extensions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// Aggregate root for one uploaded payout file (§3.3). It deliberately has no <c>Items</c> collection:
/// <see cref="PayoutItem"/> is its own aggregate, so item updates never contend on the batch row.
/// Created only by <c>PayoutBatchFactory</c> (PayRail.Infrastructure/Factories).
/// </summary>
public sealed class PayoutBatch : ITenantOwned
{
    public const int DefaultChunkSize = 500;
    public const int MaxChunkSize = 5_000;

    internal PayoutBatch()
    {
        FileName = string.Empty;
        StorageKey = string.Empty;
        Currency = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public Guid SourceAccountId { get; internal init; }

    /// <summary>Correlation id of the upload request; propagated to every event the batch produces.</summary>
    public Guid CorrelationId { get; internal init; }

    public string FileName { get; internal init; }

    public string StorageKey { get; internal init; }

    public string Currency { get; internal init; }

    /// <summary>Fixed at creation so chunk ids stay stable when a crashed run is repeated.</summary>
    public int ChunkSize { get; internal init; }

    public BatchStatus Status { get; internal set; }

    public DateTime CreatedOnUtc { get; internal init; }

    public DateTime? CompletedOnUtc { get; private set; }

    public int? ExpectedItemCount { get; private set; }

    /// <summary>Total of the reserved (valid) items, recorded when ingestion completes.</summary>
    public decimal? TotalAmount { get; private set; }

    public int? SucceededCount { get; private set; }

    public int? FailedCount { get; private set; }

    public uint Version { get; private set; }

    public Money? Total => TotalAmount is { } total ? new Money(total, Currency) : null;

    public void StartIngestion() => Transition(BatchStatus.Uploaded, BatchStatus.Ingesting);

    public void CompleteIngestion(int itemCount, Money total)
    {
        if (itemCount < 0)
        {
            throw new DomainException("Item count cannot be negative.");
        }

        if (!string.Equals(total.Currency, Currency, StringComparison.Ordinal))
        {
            throw new DomainException($"Currency mismatch: batch is {Currency}, total is {total.Currency}.");
        }

        if (total.Amount < 0m)
        {
            throw new DomainException("Total cannot be negative.");
        }

        Transition(BatchStatus.Ingesting, BatchStatus.Processing);
        ExpectedItemCount = itemCount;
        TotalAmount = total.Amount;
    }

    /// <summary>
    /// Called by the batch finalizer once every item is terminal:
    /// all succeeded → Completed, some failed → PartiallyFailed, all failed → Failed.
    /// </summary>
    public void Finalize(int succeeded, int failed, DateTime completedOnUtc)
    {
        EnsureNotTerminal();
        if (Status != BatchStatus.Processing)
        {
            throw new DomainException($"Cannot finalize a batch in status {Status}.");
        }

        if (succeeded < 0 || failed < 0)
        {
            throw new DomainException("Counts cannot be negative.");
        }

        if (succeeded + failed != ExpectedItemCount)
        {
            throw new DomainException(
                $"Cannot finalize: {succeeded} succeeded + {failed} failed != {ExpectedItemCount} expected.");
        }

        Status = (succeeded, failed) switch
        {
            (_, 0) => BatchStatus.Completed,
            (0, _) => BatchStatus.Failed,
            _ => BatchStatus.PartiallyFailed,
        };
        SucceededCount = succeeded;
        FailedCount = failed;
        CompletedOnUtc = completedOnUtc;
    }

    private void Transition(BatchStatus from, BatchStatus to)
    {
        EnsureNotTerminal();
        if (Status != from)
        {
            throw new DomainException($"Invalid batch transition {Status} → {to}.");
        }

        Status = to;
    }

    private void EnsureNotTerminal()
    {
        if (Status.IsTerminal())
        {
            throw new DomainException($"Batch {Id} is already {Status}.");
        }
    }
}
