using PayRail.Domain.Batches;

namespace PayRail.Api.Endpoints;

public sealed record CreatePayoutBatchRequest(Guid SourceAccountId, string Currency, string? FileName, int? ChunkSize, List<PayoutRowRequest>? Items);

public sealed record PayoutRowRequest(string? RecipientIdentifier, decimal Amount, string? ExternalReference, string? RecipientName);

public sealed record PayoutBatchAcceptedResponse(Guid BatchId, BatchStatus Status, DateTime CreatedOnUtc, string StatusUrl);

public sealed record ProviderWebhookRequest(string? EventId, string? Reference, string? Status, string? ProviderReference, string? ErrorCode, string? ErrorMessage);
