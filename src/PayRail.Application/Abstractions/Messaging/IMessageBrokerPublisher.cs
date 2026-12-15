namespace PayRail.Application.Abstractions.Messaging;

/// <summary>Broker port. Called only by the outbox dispatcher.</summary>
public interface IMessageBrokerPublisher
{
    Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken);
}
