namespace PayRail.Contracts;

/// <summary>Base contract for every integration event published through the transactional outbox.</summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }

    Guid CorrelationId { get; }

    DateTime OccurredOnUtc { get; }
}

/// <summary>
/// Every PayRail integration event belongs to exactly one tenant (§11.6.1). Consumers use it to
/// scope their unit of work (EF Core query filters + PostgreSQL row-level security).
/// </summary>
public interface ITenantScopedEvent : IIntegrationEvent
{
    Guid TenantId { get; }
}
