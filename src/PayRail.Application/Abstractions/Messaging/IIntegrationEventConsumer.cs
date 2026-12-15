using PayRail.Contracts;

namespace PayRail.Application.Abstractions.Messaging;

/// <summary>
/// A saga consumer. Infrastructure's consumer host creates a DI scope per message, sets the tenant from
/// <see cref="ITenantScopedEvent.TenantId"/>, and calls <see cref="ConsumeAsync"/>. Returning normally
/// acknowledges the message; throwing makes the broker redeliver it (and eventually dead-letter it).
/// </summary>
public interface IIntegrationEventConsumer<in TEvent>
    where TEvent : ITenantScopedEvent
{
    Task ConsumeAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}
