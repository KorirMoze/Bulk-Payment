using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;

namespace PayRail.Infrastructure.Factories;

/// <summary>
/// The id needs no <c>DeterministicId</c>: the row commits only together with its transition, and the <c>xmin</c>
/// check on <c>payout_batches</c> already stops the same transition committing twice.
/// </summary>
public sealed class PayoutBatchStatusChangeFactory : IPayoutBatchStatusChangeFactory
{
    public const int MaxReasonLength = 512;

    public PayoutBatchStatusChange Record(PayoutBatch batch, BatchStatus? fromStatus, string? reason, DateTime occurredOnUtc)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (fromStatus == batch.Status)
        {
            throw new DomainException($"Batch {batch.Id} is already {batch.Status}; there is no status change to record.");
        }

        if (reason is { Length: > MaxReasonLength })
        {
            reason = reason[..MaxReasonLength];
        }

        return new PayoutBatchStatusChange
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(DateTime.SpecifyKind(occurredOnUtc, DateTimeKind.Utc))),
            TenantId = batch.TenantId,
            BatchId = batch.Id,
            FromStatus = fromStatus,
            ToStatus = batch.Status,
            Reason = reason,
            CorrelationId = batch.CorrelationId,
            OccurredOnUtc = occurredOnUtc,
        };
    }
}
