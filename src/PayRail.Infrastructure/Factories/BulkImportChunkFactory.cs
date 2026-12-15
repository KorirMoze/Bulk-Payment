using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Infrastructure.Factories;

public sealed class BulkImportChunkFactory : IBulkImportChunkFactory
{
    public BulkImportChunk Create(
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
