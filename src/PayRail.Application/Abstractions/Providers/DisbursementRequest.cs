using PayRail.Domain.Common;

namespace PayRail.Application.Abstractions.Providers;

public sealed record DisbursementRequest(
    Guid PayoutItemId,
    Guid TenantId,
    string RecipientIdentifier,
    Money Amount,
    string? ExternalReference);
