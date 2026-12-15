using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

public interface IBulkImportChunkRepository
{
    Task<bool> ExistsAsync(Guid chunkId, CancellationToken cancellationToken);

    void Add(BulkImportChunk chunk);

    Task<ChunkTotals> GetTotalsAsync(Guid batchId, CancellationToken cancellationToken);
}
