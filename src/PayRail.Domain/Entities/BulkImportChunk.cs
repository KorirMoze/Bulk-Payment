using PayRail.Domain.Common;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// Marker row committed together with a chunk's items (§5.3). Its existence means the chunk is done:
/// a rerun skips it, and its deterministic id makes a concurrent duplicate fail on the primary key.
/// </summary>
public sealed class BulkImportChunk : ITenantOwned
{
    private BulkImportChunk()
    {
    }

    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public Guid BatchId { get; init; }

    public int ChunkIndex { get; init; }

    public int ItemCount { get; init; }

    public int ReservedItemCount { get; init; }

    public decimal ReservedAmount { get; init; }

    public DateTime ProcessedOnUtc { get; init; }

    public static BulkImportChunk Create(
        Guid tenantId,
        Guid batchId,
        int chunkIndex,
        int itemCount,
        int reservedItemCount,
        Money reservedAmount,
        DateTime processedOnUtc)
    {
        if (chunkIndex < 0)
        {
            throw new DomainException("Chunk index cannot be negative.");
        }

        if (itemCount < 1 || reservedItemCount < 0 || reservedItemCount > itemCount)
        {
            throw new DomainException("Invalid chunk item counts.");
        }

        return new BulkImportChunk
        {
            Id = DeterministicId.ForChunk(batchId, chunkIndex),
            TenantId = tenantId,
            BatchId = batchId,
            ChunkIndex = chunkIndex,
            ItemCount = itemCount,
            ReservedItemCount = reservedItemCount,
            ReservedAmount = reservedAmount.Amount,
            ProcessedOnUtc = processedOnUtc,
        };
    }
}
