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

        var byStatus = await db.PayoutItems.AsNoTracking()
            .Where(i => i.BatchId == batchId)
            .GroupBy(i => i.Status)
            .Select(g => new { g.Key, Count = g.Count(), Amount = g.Sum(i => i.Amount) })
            .ToListAsync(cancellationToken);

        var chunks = await db.BulkImportChunks.AsNoTracking()
            .Where(c => c.BatchId == batchId)
            .GroupBy(c => c.BatchId)
            .Select(g => new { Count = g.Count(), Rows = g.Sum(c => c.ItemCount) })
            .FirstOrDefaultAsync(cancellationToken);

        return new PayoutBatchView(
            batch.Id, batch.SourceAccountId, batch.FileName, batch.Currency, batch.Status, batch.ChunkSize,
            batch.ExpectedItemCount, batch.TotalAmount, batch.SucceededCount, batch.FailedCount,
            batch.CreatedOnUtc, batch.CompletedOnUtc,
            byStatus.ToDictionary(x => x.Key, x => x.Count),
            byStatus.ToDictionary(x => x.Key, x => x.Amount),
            chunks?.Count ?? 0,
            chunks?.Rows ?? 0);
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

    public async Task<TokenPage<PayoutBatchSummaryView>> ListBatchesAsync(
        Guid? sourceAccountId, BatchStatus? status, BatchPageToken? after, int take, CancellationToken cancellationToken)
    {
        var query = db.PayoutBatches.AsNoTracking();
        if (sourceAccountId is { } accountId)
        {
            query = query.Where(b => b.SourceAccountId == accountId);
        }

        if (status is { } s)
        {
            query = query.Where(b => b.Status == s);
        }

        if (after is not null)
        {
            // Row-value comparison (created_on_utc, id) < (@created, @id): same order as the ORDER BY below.
            query = query.Where(b => EF.Functions.LessThan(
                ValueTuple.Create(b.CreatedOnUtc, b.Id),
                ValueTuple.Create(after.CreatedOnUtc, after.Id)));
        }

        var batches = await query
            .OrderByDescending(b => b.CreatedOnUtc)
            .ThenByDescending(b => b.Id)
            .Take(take + 1)
            .ToListAsync(cancellationToken);

        var hasMore = batches.Count > take;
        var page = hasMore ? batches[..take] : batches;
        var ids = page.Select(b => b.Id).ToList();

        var counts = (await db.PayoutItems.AsNoTracking()
                .Where(i => ids.Contains(i.BatchId))
                .GroupBy(i => new { i.BatchId, i.Status })
                .Select(g => new { g.Key.BatchId, g.Key.Status, Count = g.Count() })
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.BatchId);

        var chunks = await db.BulkImportChunks.AsNoTracking()
            .Where(c => ids.Contains(c.BatchId))
            .GroupBy(c => c.BatchId)
            .Select(g => new { BatchId = g.Key, Count = g.Count(), Rows = g.Sum(c => c.ItemCount) })
            .ToDictionaryAsync(x => x.BatchId, cancellationToken);

        var items = page.Select(b => new PayoutBatchSummaryView(
            b.Id, b.SourceAccountId, b.FileName, b.Currency, b.Status, b.ExpectedItemCount, b.TotalAmount,
            b.CreatedOnUtc, b.CompletedOnUtc,
            counts[b.Id].ToDictionary(x => x.Status, x => x.Count),
            chunks.TryGetValue(b.Id, out var c) ? c.Count : 0,
            chunks.TryGetValue(b.Id, out var r) ? r.Rows : 0)).ToList();

        var next = hasMore ? new BatchPageToken(page[^1].CreatedOnUtc, page[^1].Id).Encode() : null;
        return new TokenPage<PayoutBatchSummaryView>(items, next);
    }

    public async Task<PayoutBatchLedgerSummaryView> GetBatchLedgerSummaryAsync(Guid batchId, string currency, CancellationToken cancellationToken)
    {
        var byType = await (
                from entry in db.LedgerEntries.AsNoTracking()
                join item in db.PayoutItems.AsNoTracking() on entry.PayoutItemId equals item.Id
                where item.BatchId == batchId
                group entry by entry.EntryType into g
                select new { g.Key, Count = g.Count(), Amount = g.Sum(e => e.Amount) })
            .ToDictionaryAsync(x => x.Key, cancellationToken);

        var inFlight = await db.PayoutItems.AsNoTracking()
            .Where(i => i.BatchId == batchId && (i.Status == PayoutStatus.Pending || i.Status == PayoutStatus.Processing))
            .SumAsync(i => i.Amount, cancellationToken);

        (int Count, decimal Amount) Of(LedgerEntryType type) =>
            byType.TryGetValue(type, out var x) ? (x.Count, x.Amount) : (0, 0m);

        var holds = Of(LedgerEntryType.ReservationHold);
        var settlements = Of(LedgerEntryType.DisbursementSettlement);
        var compensations = Of(LedgerEntryType.CompensationCredit);
        return new PayoutBatchLedgerSummaryView(
            batchId, currency,
            holds.Count, holds.Amount,
            settlements.Count, settlements.Amount,
            compensations.Count, compensations.Amount,
            inFlight);
    }

    public IAsyncEnumerable<PayoutItemView> StreamItemsAsync(Guid batchId, PayoutStatus? status, CancellationToken cancellationToken)
    {
        var query = db.PayoutItems.AsNoTracking().Where(i => i.BatchId == batchId);
        if (status is { } s)
        {
            query = query.Where(i => i.Status == s);
        }

        return query
            .OrderBy(i => i.LineNumber)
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
            .AsAsyncEnumerable();
    }

    public async Task<IReadOnlyList<FundingAccountView>> ListAccountsAsync(CancellationToken cancellationToken) =>
        await db.FundingAccounts.AsNoTracking()
            .OrderBy(a => a.Currency)
            .ThenBy(a => a.Id)
            .Select(a => new FundingAccountView(a.Id, a.Currency, a.AvailableBalance, a.ReservedBalance))
            .ToListAsync(cancellationToken);

    public async Task<OpsSummaryView> GetOpsSummaryAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken)
    {
        var ledger = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.OccurredOnUtc >= fromUtc && e.OccurredOnUtc < toUtc
                        && (e.EntryType == LedgerEntryType.DisbursementSettlement || e.EntryType == LedgerEntryType.CompensationCredit))
            .GroupBy(e => new { e.Currency, e.EntryType })
            .Select(g => new { g.Key.Currency, g.Key.EntryType, Count = g.Count(), Amount = g.Sum(e => e.Amount) })
            .ToListAsync(cancellationToken);

        var failed = await db.PayoutItems.AsNoTracking()
            .Where(i => i.Status == PayoutStatus.Failed && i.UpdatedOnUtc >= fromUtc && i.UpdatedOnUtc < toUtc)
            .GroupBy(i => i.Currency)
            .Select(g => new { Currency = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Currency, x => x.Count, cancellationToken);

        var processing = await db.PayoutItems.AsNoTracking()
            .Where(i => i.Status == PayoutStatus.Processing)
            .GroupBy(i => i.Currency)
            .Select(g => new { Currency = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Currency, x => x.Count, cancellationToken);

        var balances = await db.FundingAccounts.AsNoTracking()
            .GroupBy(a => a.Currency)
            .Select(g => new { Currency = g.Key, Available = g.Sum(a => a.AvailableBalance), Reserved = g.Sum(a => a.ReservedBalance) })
            .ToDictionaryAsync(x => x.Currency, cancellationToken);

        var currencies = ledger.Select(x => x.Currency)
            .Concat(failed.Keys).Concat(processing.Keys).Concat(balances.Keys)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        var rows = currencies.Select(currency =>
        {
            var paid = ledger.FirstOrDefault(x => x.Currency == currency && x.EntryType == LedgerEntryType.DisbursementSettlement);
            var released = ledger.FirstOrDefault(x => x.Currency == currency && x.EntryType == LedgerEntryType.CompensationCredit);
            balances.TryGetValue(currency, out var balance);
            return new CurrencyOpsSummaryView(
                currency,
                paid?.Count ?? 0, paid?.Amount ?? 0m,
                released?.Count ?? 0, released?.Amount ?? 0m,
                failed.GetValueOrDefault(currency),
                processing.GetValueOrDefault(currency),
                balance?.Available ?? 0m,
                balance?.Reserved ?? 0m);
        }).ToList();

        return new OpsSummaryView(fromUtc, toUtc, rows);
    }
}
