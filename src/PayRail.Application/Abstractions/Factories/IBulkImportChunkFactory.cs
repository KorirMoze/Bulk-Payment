using PayRail.Domain.Entities;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>
/// Creates the "chunk done" marker with its deterministic id (§5.3). Implemented by <c>BulkImportChunkFactory</c>
/// in PayRail.Infrastructure.
/// </summary>
public interface IBulkImportChunkFactory
{
    BulkImportChunk Create(
        Guid tenantId,
        Guid batchId,
        int chunkIndex,
        int itemCount,
        int reservedItemCount,
        Money reservedAmount,
        DateTime processedOnUtc);
}
