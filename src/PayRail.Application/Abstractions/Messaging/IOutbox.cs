using PayRail.Contracts;

namespace PayRail.Application.Abstractions.Messaging;

/// <summary>
/// Stages integration events as <c>outbox_messages</c> rows in the current unit of work (§1.3).
/// Nothing is published here: only <c>OutboxDispatcherWorker</c> talks to the broker.
/// </summary>
public interface IOutbox
{
    void Add(ITenantScopedEvent integrationEvent);
}

/// <summary>Stages an <c>inbox_messages</c> row (composite key message id + consumer name) for deduplication.</summary>
public interface IInbox
{
    void Add(Guid messageId, string consumerName, Guid? tenantId);
}

/// <summary>Broker port. Called only by the outbox dispatcher.</summary>
public interface IMessageBrokerPublisher
{
    Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken);
}

/// <summary>A serialized integration event leaving the outbox.</summary>
public sealed record OutboundMessage(
    Guid MessageId,
    string Type,
    string Payload,
    Guid CorrelationId,
    Guid? TenantId,
    DateTime OccurredOnUtc);
