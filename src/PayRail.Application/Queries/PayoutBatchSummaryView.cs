using PayRail.Domain.Enums;

namespace PayRail.Application.Queries;

/// <summary>One row of the batch list. <see cref="ChunksImported"/> and <see cref="RowsImported"/> show ingestion progress.</summary>
public sealed record PayoutBatchSummaryView(
    Guid Id,
    Guid SourceAccountId,
    string FileName,
    string Currency,
    BatchStatus Status,
    int? ExpectedItemCount,
    decimal? TotalAmount,
    DateTime CreatedOnUtc,
    DateTime? CompletedOnUtc,
    IReadOnlyDictionary<PayoutStatus, int> ItemCounts,
    int ChunksImported,
    int RowsImported);
