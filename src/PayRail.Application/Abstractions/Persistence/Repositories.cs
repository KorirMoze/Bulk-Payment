using PayRail.Domain.Accounts;
using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public interface IFundingAccountRepository
{
    Task<FundingAccount?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FundingAccount account);
}

public interface IPayoutBatchRepository
{
    Task<PayoutBatch?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PayoutBatch batch);

    /// <summary>Oldest-first batch ids in the given statuses (used by background workers in system scope).</summary>
    Task<IReadOnlyList<BatchRef>> ListByStatusAsync(IReadOnlyCollection<BatchStatus> statuses, int limit, CancellationToken cancellationToken);
}

public sealed record BatchRef(Guid Id, Guid TenantId);

public interface IPayoutItemRepository
{
    Task<PayoutItem?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PayoutItem item);

    Task<bool> AnyWithFailureCodeAsync(Guid batchId, string failureCode, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<PayoutStatus, int>> CountByStatusAsync(Guid batchId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StuckPayoutItem>> ListProcessingUpdatedBeforeAsync(DateTime updatedBeforeUtc, int limit, CancellationToken cancellationToken);
}

public sealed record StuckPayoutItem(Guid Id, Guid TenantId, Guid BatchId, DateTime UpdatedOnUtc, string? ProviderReference);

public interface IBulkImportChunkRepository
{
    Task<bool> ExistsAsync(Guid chunkId, CancellationToken cancellationToken);

    void Add(BulkImportChunk chunk);

    Task<ChunkTotals> GetTotalsAsync(Guid batchId, CancellationToken cancellationToken);
}

public sealed record ChunkTotals(int ChunkCount, int ItemCount, int ReservedItemCount, decimal ReservedAmount);

public interface ILedgerEntryRepository
{
    void Add(LedgerEntry entry);
}
