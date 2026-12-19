using PayRail.Domain.Entities;
using PayRail.Domain.Enums;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>
/// Records batch status changes. Implemented by <c>PayoutBatchStatusChangeFactory</c> in PayRail.Infrastructure.
/// </summary>
public interface IPayoutBatchStatusChangeFactory
{
    /// <summary>
    /// Records the change that has just been applied to <paramref name="batch"/>: the new status is read from
    /// <c>batch.Status</c>. Call it immediately after the <c>PayoutBatchStateService</c> method (or after creating
    /// the batch, with <paramref name="fromStatus"/> = <c>null</c>) and save it in the same unit of work.
    /// </summary>
    PayoutBatchStatusChange Record(PayoutBatch batch, BatchStatus? fromStatus, string? reason, DateTime occurredOnUtc);
}
