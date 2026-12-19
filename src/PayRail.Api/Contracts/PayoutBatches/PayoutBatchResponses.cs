namespace PayRail.Api.Contracts.PayoutBatches;

/// <summary><c>202 Accepted</c> for a new (or replayed) batch. Poll <see cref="StatusUrl"/> for progress.</summary>
public sealed record PayoutBatchAcceptedResponse(Guid BatchId, string Status, DateTime CreatedOnUtc, string StatusUrl);

public sealed record PayoutBatchResponse(
    Guid Id,
    Guid SourceAccountId,
    string FileName,
    string Currency,
    string Status,
    int ChunkSize,
    int? ExpectedItemCount,
    decimal? TotalAmount,
    int? SucceededCount,
    int? FailedCount,
    DateTime CreatedOnUtc,
    DateTime? CompletedOnUtc,
    IReadOnlyDictionary<string, int> ItemCounts,
    IReadOnlyDictionary<string, decimal> AmountsByStatus,
    int ChunksImported,
    int RowsImported);

/// <summary>One row of the batch list, newest first. Ingestion progress is <see cref="ChunksImported"/> / <see cref="RowsImported"/>.</summary>
public sealed record PayoutBatchSummaryResponse(
    Guid Id,
    Guid SourceAccountId,
    string FileName,
    string Currency,
    string Status,
    int? ExpectedItemCount,
    decimal? TotalAmount,
    DateTime CreatedOnUtc,
    DateTime? CompletedOnUtc,
    IReadOnlyDictionary<string, int> ItemCounts,
    int ChunksImported,
    int RowsImported);

/// <summary>One page of batches; pass <see cref="NextPageToken"/> as <c>pageToken</c> for the next page (null = last page).</summary>
public sealed record PayoutBatchPageResponse(IReadOnlyList<PayoutBatchSummaryResponse> Items, string? NextPageToken);

/// <summary>
/// Ledger totals for the batch's items. <see cref="ReservedAmount"/> = holds − settlements − compensations; it must equal
/// <see cref="InFlightAmount"/> (Pending + Processing items), and <see cref="Balanced"/> says whether it does.
/// </summary>
public sealed record PayoutBatchLedgerSummaryResponse(
    Guid BatchId,
    string Currency,
    int HoldCount,
    decimal HoldAmount,
    int SettlementCount,
    decimal SettlementAmount,
    int CompensationCount,
    decimal CompensationAmount,
    decimal ReservedAmount,
    decimal InFlightAmount,
    bool Balanced);

/// <summary>One status change in a batch's timeline. <see cref="FromStatus"/> is null for the creation row.</summary>
public sealed record PayoutBatchStatusChangeResponse(string? FromStatus, string ToStatus, string? Reason, DateTime OccurredOnUtc);

/// <summary>A payout row. <see cref="RecipientIdentifier"/> is always masked (§7.4).</summary>
public sealed record PayoutItemResponse(
    Guid Id,
    int LineNumber,
    string RecipientIdentifier,
    decimal Amount,
    string Currency,
    string? ExternalReference,
    string? ProviderReference,
    string Status,
    string? FailureCode,
    string? FailureReason,
    DateTime UpdatedOnUtc);

/// <summary>One page of items; pass <see cref="NextAfterLine"/> as <c>afterLine</c> for the next page (null = last page).</summary>
public sealed record PayoutItemPageResponse(IReadOnlyList<PayoutItemResponse> Items, int? NextAfterLine);
