using PayRail.Domain.Enums;

namespace PayRail.Application.Queries;

/// <summary>Read-side port (no tracking, tenant-filtered).</summary>
public interface IPayoutReadRepository
{
    Task<PayoutBatchView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken);

    Task<Page<PayoutItemView>> ListItemsAsync(Guid batchId, PayoutStatus? status, int afterLine, int take, CancellationToken cancellationToken);

    /// <summary>The batch's status changes, oldest first.</summary>
    Task<IReadOnlyList<PayoutBatchStatusChangeView>> ListBatchStatusChangesAsync(Guid batchId, CancellationToken cancellationToken);

    Task<FundingAccountView?> GetAccountAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Batches newest first, after <paramref name="after"/> when given, with item counts and ingestion progress.</summary>
    Task<TokenPage<PayoutBatchSummaryView>> ListBatchesAsync(
        Guid? sourceAccountId, BatchStatus? status, BatchPageToken? after, int take, CancellationToken cancellationToken);

    /// <summary>Ledger entries for the batch's items, grouped by type, plus the amount still in flight.</summary>
    Task<PayoutBatchLedgerSummaryView> GetBatchLedgerSummaryAsync(Guid batchId, string currency, CancellationToken cancellationToken);

    /// <summary>The batch's items in line order, unmasked: callers mask before returning them.</summary>
    IAsyncEnumerable<PayoutItemView> StreamItemsAsync(Guid batchId, PayoutStatus? status, CancellationToken cancellationToken);

    Task<IReadOnlyList<FundingAccountView>> ListAccountsAsync(CancellationToken cancellationToken);

    /// <summary>Tenant-wide figures per currency for [<paramref name="fromUtc"/>, <paramref name="toUtc"/>).</summary>
    Task<OpsSummaryView> GetOpsSummaryAsync(DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken);
}
