namespace PayRail.Application.Abstractions.Persistence;

public sealed record StuckPayoutItem(Guid Id, Guid TenantId, Guid BatchId, DateTime UpdatedOnUtc, string? ProviderReference);
