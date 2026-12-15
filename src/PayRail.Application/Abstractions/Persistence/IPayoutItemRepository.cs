using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public interface IPayoutItemRepository
{
    Task<PayoutItem?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PayoutItem item);

    Task<bool> AnyWithFailureCodeAsync(Guid batchId, string failureCode, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<PayoutStatus, int>> CountByStatusAsync(Guid batchId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StuckPayoutItem>> ListProcessingUpdatedBeforeAsync(DateTime updatedBeforeUtc, int limit, CancellationToken cancellationToken);
}
