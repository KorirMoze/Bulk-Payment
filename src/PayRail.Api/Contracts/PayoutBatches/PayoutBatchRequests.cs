using Microsoft.AspNetCore.Mvc;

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
/// Multipart form of <c>POST /api/v1/payout-batches/upload</c>: a CSV file plus batch settings.
/// Bound with <c>[AsParameters]</c>, so each field maps to one form part.
/// </summary>
public sealed record UploadPayoutBatchRequest(
    IFormFile? File,
    [property: FromForm(Name = "sourceAccountId")] Guid SourceAccountId,
    [property: FromForm(Name = "currency")] string? Currency,
    [property: FromForm(Name = "chunkSize")] int? ChunkSize);

/// <summary>Query string of <c>GET /api/v1/payout-batches/{batchId}/items</c> (keyset paging by line number).</summary>
public sealed record ListPayoutItemsRequest(string? Status, int? AfterLine, int? Take);
