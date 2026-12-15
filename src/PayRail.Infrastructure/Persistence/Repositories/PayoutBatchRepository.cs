using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Batches;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Infrastructure.Persistence.Repositories;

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
