namespace PayRail.Api.Contracts.PayoutBatches;

/// <summary>Body of <c>POST /api/v1/payout-batches</c>: up to 10,000 rows sent as JSON.</summary>
public sealed record CreatePayoutBatchRequest(
    Guid SourceAccountId,
    string? Currency,
    string? FileName,
    int? ChunkSize,
    IReadOnlyList<PayoutRowRequest>? Items);

public sealed record PayoutRowRequest(
    string? RecipientIdentifier,
    decimal Amount,
    string? ExternalReference,
    string? RecipientName);

/// <summary>
/// Multipart form of <c>POST /api/v1/payout-batches/upload</c>: a CSV file (<c>file</c>) plus batch settings
/// (<c>sourceAccountId</c>, <c>currency</c>, <c>chunkSize</c>). Form field names match case-insensitively.
/// </summary>
public sealed record UploadPayoutBatchRequest(
    IFormFile? File,
    Guid SourceAccountId,
    string? Currency,
    int? ChunkSize);

/// <summary>Query string of <c>GET /api/v1/payout-batches/{batchId}/items</c> (keyset paging by line number).</summary>
public sealed record ListPayoutItemsRequest(string? Status, int? AfterLine, int? Take);

/// <summary>Query string of <c>GET /api/v1/payout-batches</c> (newest first; continue with <c>pageToken</c>).</summary>
public sealed record ListPayoutBatchesRequest(Guid? SourceAccountId, string? Status, string? PageToken, int? Take);

/// <summary>Query string of <c>GET /api/v1/payout-batches/{batchId}/items/export</c>.</summary>
public sealed record ExportPayoutItemsRequest(string? Status);
