using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Infrastructure.Persistence.Repositories;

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
