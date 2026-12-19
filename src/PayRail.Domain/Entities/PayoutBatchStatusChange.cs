using PayRail.Domain.Common;
using PayRail.Domain.Enums;

namespace PayRail.Domain.Entities;

/// <summary>
/// Append-only record of one <see cref="PayoutBatch"/> status change, written in the same transaction as the change,
/// so every batch has a timeline (when it started ingesting, when and how it finished). Rows are never updated or
/// deleted. Created only by <c>PayoutBatchStatusChangeFactory</c> (PayRail.Infrastructure/Factories).
/// </summary>
public sealed class PayoutBatchStatusChange : ITenantOwned
{
    internal PayoutBatchStatusChange()
    {
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public Guid BatchId { get; internal init; }

    /// <summary>The status before the change; <c>null</c> for the row written when the batch is created.</summary>
    public BatchStatus? FromStatus { get; internal init; }

    public BatchStatus ToStatus { get; internal init; }

    /// <summary>Short, human-readable context, e.g. "1,198 succeeded, 2 failed".</summary>
    public string? Reason { get; internal init; }

    public Guid CorrelationId { get; internal init; }

    public DateTime OccurredOnUtc { get; internal init; }
}
