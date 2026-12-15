namespace PayRail.Contracts;

/// <summary>Staged during chunk ingestion for every valid row whose funds were reserved.</summary>
public sealed record PayoutItemRequestedEvent(
    Guid EventId,
    Guid CorrelationId,
    DateTime OccurredOnUtc,
    Guid TenantId,
    Guid PayoutItemId,
    Guid BatchId,
    Guid AccountId,
    decimal Amount,
    string Currency) : ITenantScopedEvent;

/// <summary>Staged when settlement is confirmed (provider sync response, verified webhook or reconciliation).</summary>
public sealed record PayoutItemSucceededEvent(
    Guid EventId,
    Guid CorrelationId,
    DateTime OccurredOnUtc,
    Guid TenantId,
    Guid PayoutItemId,
    string ProviderReference) : ITenantScopedEvent;

/// <summary>Staged only for a terminal provider rejection. Never for an unknown outcome (§4.2).</summary>
public sealed record PayoutItemFailedEvent(
    Guid EventId,
    Guid CorrelationId,
    DateTime OccurredOnUtc,
    Guid TenantId,
    Guid PayoutItemId,
    string FailureCode,
    string FailureReason) : ITenantScopedEvent;
