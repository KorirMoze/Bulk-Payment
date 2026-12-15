using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public interface IBulkImportChunkRepository
{
    Task<bool> ExistsAsync(Guid chunkId, CancellationToken cancellationToken);

    void Add(BulkImportChunk chunk);

    Task<ChunkTotals> GetTotalsAsync(Guid batchId, CancellationToken cancellationToken);
}
