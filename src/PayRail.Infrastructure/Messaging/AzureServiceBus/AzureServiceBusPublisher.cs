using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Messaging;

namespace PayRail.Infrastructure.Messaging.AzureServiceBus;

/// <summary>
/// Production publisher. <c>MessageId</c> = <c>EventId</c>, so enabling duplicate detection on the topic also
/// drops re-published outbox rows. Subject = event type (subscriptions filter on it).
/// </summary>
internal sealed class AzureServiceBusPublisher(ServiceBusClientProvider clients) : IMessageBrokerPublisher, IAsyncDisposable
{
    private readonly Lazy<ServiceBusSender> _sender = new(() => clients.Client.CreateSender(clients.Options.Topic));

    public Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        var busMessage = new ServiceBusMessage(BinaryData.FromString(message.Payload))
        {
            MessageId = message.MessageId.ToString("D"),
            CorrelationId = message.CorrelationId.ToString("D"),
            Subject = message.Type,
            ContentType = "application/json",
        };
        busMessage.ApplicationProperties["tenant-id"] = message.TenantId?.ToString("D");
        busMessage.ApplicationProperties["traceparent"] = System.Diagnostics.Activity.Current?.Id;
        return _sender.Value.SendMessageAsync(busMessage, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_sender.IsValueCreated)
        {
            await _sender.Value.DisposeAsync();
        }
    }
}
