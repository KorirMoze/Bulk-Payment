using PayRail.Domain.Entities;
using PayRail.Domain.Enums;

namespace PayRail.Application.Abstractions.Persistence;

public interface IPayoutItemRepository
{
    Task<PayoutItem?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PayoutItem item);

    Task<bool> AnyWithFailureCodeAsync(Guid batchId, string failureCode, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<PayoutStatus, int>> CountByStatusAsync(Guid batchId, CancellationToken cancellationToken);

    Task<IReadOnlyList<StuckPayoutItem>> ListProcessingUpdatedBeforeAsync(DateTime updatedBeforeUtc, int limit, CancellationToken cancellationToken);
}
