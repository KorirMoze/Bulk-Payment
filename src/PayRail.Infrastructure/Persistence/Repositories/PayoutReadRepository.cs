using Microsoft.EntityFrameworkCore;
using PayRail.Application.Queries;
using PayRail.Domain.Enums;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class PayoutReadRepository(PayRailDbContext db) : IPayoutReadRepository
{
    public async Task<PayoutBatchView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await db.PayoutBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, cancellationToken);
        if (batch is null)
        {
            return null;
        }

        var counts = await db.PayoutItems.AsNoTracking()
            .Where(i => i.BatchId == batchId)
            .GroupBy(i => i.Status)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        return new PayoutBatchView(
            batch.Id, batch.SourceAccountId, batch.FileName, batch.Currency, batch.Status, batch.ChunkSize,
            batch.ExpectedItemCount, batch.TotalAmount, batch.SucceededCount, batch.FailedCount,
            batch.CreatedOnUtc, batch.CompletedOnUtc, counts);
    }

    public async Task<Page<PayoutItemView>> ListItemsAsync(Guid batchId, PayoutStatus? status, int afterLine, int take, CancellationToken cancellationToken)
    {
        var query = db.PayoutItems.AsNoTracking().Where(i => i.BatchId == batchId && i.LineNumber > afterLine);
        if (status is { } s)
        {
            query = query.Where(i => i.Status == s);
        }

        var rows = await query
            .OrderBy(i => i.LineNumber)
            .Take(take + 1)
            .Select(i => new PayoutItemView(
                i.Id,
                i.LineNumber,
                i.RecipientIdentifier,
                i.Amount,
                i.Currency,
                i.ExternalReference,
                i.ProviderReference,
                i.Status,
                i.FailureCode,
                i.FailureReason,
                i.UpdatedOnUtc))
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > take;
        var items = hasMore ? rows[..take] : rows;
        return new Page<PayoutItemView>(items, hasMore ? items[^1].LineNumber : null);
    }

    public async Task<IReadOnlyList<PayoutBatchStatusChangeView>> ListBatchStatusChangesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await db.PayoutBatchStatusChanges.AsNoTracking()
            .Where(c => c.BatchId == batchId)
            .OrderBy(c => c.OccurredOnUtc)
            .ThenBy(c => c.Id)
            .Select(c => new PayoutBatchStatusChangeView(c.FromStatus, c.ToStatus, c.Reason, c.OccurredOnUtc))
            .ToListAsync(cancellationToken);

    public Task<FundingAccountView?> GetAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.FundingAccounts.AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => new FundingAccountView(a.Id, a.Currency, a.AvailableBalance, a.ReservedBalance))
            .FirstOrDefaultAsync(cancellationToken);
}
