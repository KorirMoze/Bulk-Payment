using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Payouts;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class BulkImportChunkRepository(PayRailDbContext db) : IBulkImportChunkRepository
{
    public Task<bool> ExistsAsync(Guid chunkId, CancellationToken cancellationToken) =>
        db.BulkImportChunks.AsNoTracking().AnyAsync(x => x.Id == chunkId, cancellationToken);

    public void Add(BulkImportChunk chunk) => db.BulkImportChunks.Add(chunk);

    public async Task<ChunkTotals> GetTotalsAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var totals = await db.BulkImportChunks.AsNoTracking()
            .Where(x => x.BatchId == batchId)
            .GroupBy(_ => 1)
            .Select(g => new ChunkTotals(g.Count(), g.Sum(x => x.ItemCount), g.Sum(x => x.ReservedItemCount), g.Sum(x => x.ReservedAmount)))
            .SingleOrDefaultAsync(cancellationToken);
        return totals ?? new ChunkTotals(0, 0, 0, 0m);
    }
}
