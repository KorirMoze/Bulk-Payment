using PayRail.Domain.Enums;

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
    IReadOnlyDictionary<PayoutStatus, int> ItemCounts,
    IReadOnlyDictionary<PayoutStatus, decimal> AmountsByStatus,
    int ChunksImported,
    int RowsImported);
