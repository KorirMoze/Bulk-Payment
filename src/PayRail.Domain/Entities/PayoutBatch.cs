using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// One uploaded payout file (§3.3). It deliberately has no <c>Items</c> collection: <see cref="PayoutItem"/> is its
/// own aggregate, so item updates never contend on the batch row. Created by <c>PayoutBatchFactory</c>
/// (PayRail.Infrastructure/Factories); status changes only through <see cref="Services.PayoutBatchStateService"/>.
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

    public DateTime? CompletedOnUtc { get; internal set; }

    public int? ExpectedItemCount { get; internal set; }

    /// <summary>Total of the reserved (valid) items, recorded when ingestion completes.</summary>
    public decimal? TotalAmount { get; internal set; }

    public int? SucceededCount { get; internal set; }

    public int? FailedCount { get; internal set; }

    public uint Version { get; private set; }

    public Money? Total => TotalAmount is { } total ? new Money(total, Currency) : null;
}
