using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Extensions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// Aggregate root for one uploaded payout file (§3.3). It deliberately has no <c>Items</c> collection:
/// <see cref="Payouts.PayoutItem"/> is its own aggregate, so item updates never contend on the batch row.
/// </summary>
public sealed class PayoutBatch : ITenantOwned
{
    public const int DefaultChunkSize = 500;
    public const int MaxChunkSize = 5_000;

    private PayoutBatch()
    {
        FileName = string.Empty;
        StorageKey = string.Empty;
        Currency = string.Empty;
    }

    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public Guid SourceAccountId { get; init; }

    /// <summary>Correlation id of the upload request; propagated to every event the batch produces.</summary>
    public Guid CorrelationId { get; init; }

    public string FileName { get; init; }

    public string StorageKey { get; init; }

    public string Currency { get; init; }

    /// <summary>Fixed at creation so chunk ids stay stable when a crashed run is repeated.</summary>
    public int ChunkSize { get; init; }

    public BatchStatus Status { get; private set; }

    public DateTime CreatedOnUtc { get; init; }

    public DateTime? CompletedOnUtc { get; private set; }

    public int? ExpectedItemCount { get; private set; }

    /// <summary>Total of the reserved (valid) items, recorded when ingestion completes.</summary>
    public decimal? TotalAmount { get; private set; }

    public int? SucceededCount { get; private set; }

    public int? FailedCount { get; private set; }

    public uint Version { get; private set; }

    public static PayoutBatch Create(
        Guid id,
        Guid tenantId,
        Guid sourceAccountId,
        string accountCurrency,
        string fileName,
        string storageKey,
        string currency,
        int chunkSize,
        Guid correlationId,
        DateTime createdOnUtc)
    {
        if (id == Guid.Empty || tenantId == Guid.Empty || sourceAccountId == Guid.Empty)
        {
            throw new DomainException("Batch, tenant and source account ids are required.");
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new DomainException("File name is required.");
        }

        if (string.IsNullOrWhiteSpace(storageKey))
        {
            throw new DomainException("Storage key is required.");
        }

        var normalized = CurrencyRegistry.Normalize(currency);
        if (!string.Equals(normalized, CurrencyRegistry.Normalize(accountCurrency), StringComparison.Ordinal))
        {
            throw new DomainException($"Batch currency {normalized} must equal the source account currency {accountCurrency}.");
        }

        if (chunkSize is < 1 or > MaxChunkSize)
        {
            throw new DomainException($"Chunk size must be between 1 and {MaxChunkSize}.");
        }

        if (createdOnUtc.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("CreatedOnUtc must be a UTC timestamp.");
        }

        return new PayoutBatch
        {
            Id = id,
            TenantId = tenantId,
            SourceAccountId = sourceAccountId,
            CorrelationId = correlationId == Guid.Empty ? id : correlationId,
            FileName = fileName.Trim(),
            StorageKey = storageKey,
            Currency = normalized,
            ChunkSize = chunkSize,
            Status = BatchStatus.Uploaded,
            CreatedOnUtc = createdOnUtc,
        };
    }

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
