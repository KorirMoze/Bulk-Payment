using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Accounts;
using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class FundingAccountRepository(PayRailDbContext db) : IFundingAccountRepository
{
    public Task<FundingAccount?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.FundingAccounts.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(FundingAccount account) => db.FundingAccounts.Add(account);
}

internal sealed class PayoutBatchRepository(PayRailDbContext db) : IPayoutBatchRepository
{
    public Task<PayoutBatch?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.PayoutBatches.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(PayoutBatch batch) => db.PayoutBatches.Add(batch);

    public async Task<IReadOnlyList<BatchRef>> ListByStatusAsync(
        IReadOnlyCollection<BatchStatus> statuses, int limit, CancellationToken cancellationToken) =>
        await db.PayoutBatches.AsNoTracking()
            .Where(x => statuses.Contains(x.Status))
            .OrderBy(x => x.CreatedOnUtc)
            .Take(limit)
            .Select(x => new BatchRef(x.Id, x.TenantId))
            .ToListAsync(cancellationToken);
}

internal sealed class PayoutItemRepository(PayRailDbContext db) : IPayoutItemRepository
{
    public Task<PayoutItem?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.PayoutItems.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(PayoutItem item) => db.PayoutItems.Add(item);

    public Task<bool> AnyWithFailureCodeAsync(Guid batchId, string failureCode, CancellationToken cancellationToken) =>
        db.PayoutItems.AsNoTracking().AnyAsync(x => x.BatchId == batchId && x.FailureCode == failureCode, cancellationToken);

    public async Task<IReadOnlyDictionary<PayoutStatus, int>> CountByStatusAsync(Guid batchId, CancellationToken cancellationToken) =>
        await db.PayoutItems.AsNoTracking()
            .Where(x => x.BatchId == batchId)
            .GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, cancellationToken);

    public async Task<IReadOnlyList<StuckPayoutItem>> ListProcessingUpdatedBeforeAsync(
        DateTime updatedBeforeUtc, int limit, CancellationToken cancellationToken) =>
        await db.PayoutItems.AsNoTracking()
            .Where(x => x.Status == PayoutStatus.Processing && x.UpdatedOnUtc < updatedBeforeUtc)
            .OrderBy(x => x.UpdatedOnUtc)
            .Take(limit)
            .Select(x => new StuckPayoutItem(x.Id, x.TenantId, x.BatchId, x.UpdatedOnUtc, x.ProviderReference))
            .ToListAsync(cancellationToken);
}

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

internal sealed class LedgerEntryRepository(PayRailDbContext db) : ILedgerEntryRepository
{
    public void Add(LedgerEntry entry) => db.LedgerEntries.Add(entry);
}
