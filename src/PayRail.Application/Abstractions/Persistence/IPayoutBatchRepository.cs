using PayRail.Domain.Batches;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public interface IPayoutBatchRepository
{
    Task<PayoutBatch?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(PayoutBatch batch);

    /// <summary>Oldest-first batch ids in the given statuses (used by background workers in system scope).</summary>
    Task<IReadOnlyList<BatchRef>> ListByStatusAsync(IReadOnlyCollection<BatchStatus> statuses, int limit, CancellationToken cancellationToken);
}
