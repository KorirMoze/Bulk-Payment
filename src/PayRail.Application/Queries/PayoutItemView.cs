using PayRail.Domain.Payouts;

namespace PayRail.Application.Queries;

public sealed record PayoutItemView(
    Guid Id,
    int LineNumber,
    string RecipientIdentifier,
    decimal Amount,
    string Currency,
    string? ExternalReference,
    string? ProviderReference,
    PayoutStatus Status,
    string? FailureCode,
    string? FailureReason,
    DateTime UpdatedOnUtc);
