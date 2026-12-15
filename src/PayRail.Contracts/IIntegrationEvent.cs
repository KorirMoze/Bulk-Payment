namespace PayRail.Contracts;

/// <summary>Base contract for every integration event published through the transactional outbox.</summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }

    Guid CorrelationId { get; }

    DateTime OccurredOnUtc { get; }
}
