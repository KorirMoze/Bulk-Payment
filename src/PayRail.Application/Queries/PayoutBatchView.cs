using PayRail.Domain.Batches;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Queries;

public sealed record PayoutBatchView(
    Guid Id,
    Guid SourceAccountId,
    string FileName,
    string Currency,
    BatchStatus Status,
    int ChunkSize,
    int? ExpectedItemCount,
    decimal? TotalAmount,
    int? SucceededCount,
    int? FailedCount,
    DateTime CreatedOnUtc,
    DateTime? CompletedOnUtc,
    IReadOnlyDictionary<PayoutStatus, int> ItemCounts);
