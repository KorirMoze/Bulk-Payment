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
