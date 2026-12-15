using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Messaging;

namespace PayRail.Infrastructure.Messaging.AzureServiceBus;

internal sealed class ServiceBusClientProvider(IOptions<MessagingOptions> options) : IAsyncDisposable
{
    private readonly Lazy<ServiceBusClient> _client = new(() => new ServiceBusClient(
        options.Value.AzureServiceBus.ConnectionString
            ?? throw new InvalidOperationException("Messaging:AzureServiceBus:ConnectionString is not configured.")));

    public ServiceBusClient Client => _client.Value;

    public AzureServiceBusOptions Options => options.Value.AzureServiceBus;

    public async ValueTask DisposeAsync()
    {
        if (_client.IsValueCreated)
        {
            await _client.Value.DisposeAsync();
        }
    }
}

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

/// <summary>
/// One <see cref="ServiceBusProcessor"/> per consumer subscription (provisioned by infrastructure-as-code with a
/// <c>sys.Label = '{EventType}'</c> filter). Complete on success; abandon on failure so <c>MaxDeliveryCount</c>
/// eventually moves poison messages to the subscription's dead-letter queue.
/// </summary>
internal sealed class AzureServiceBusConsumerHost(
    ServiceBusClientProvider clients,
    InboundMessageDispatcher dispatcher,
    ILogger<AzureServiceBusConsumerHost> logger) : BackgroundService
{
    private readonly List<ServiceBusProcessor> _processors = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        foreach (var registration in InboundMessageDispatcher.Registrations)
        {
            var processor = clients.Client.CreateProcessor(clients.Options.Topic, registration.ConsumerName, new ServiceBusProcessorOptions
            {
                AutoCompleteMessages = false,
                MaxConcurrentCalls = clients.Options.MaxConcurrentCalls,
            });
            processor.ProcessMessageAsync += async args =>
            {
                var traceParent = args.Message.ApplicationProperties.TryGetValue("traceparent", out var tp) ? tp as string : null;
                await dispatcher.DispatchAsync(registration, args.Message.Body.ToMemory(), traceParent, args.CancellationToken);
                await args.CompleteMessageAsync(args.Message, args.CancellationToken);
            };
            processor.ProcessErrorAsync += args =>
            {
                logger.LogWarning(args.Exception, "Service Bus processing error for {Consumer} ({Source})", registration.ConsumerName, args.ErrorSource);
                return Task.CompletedTask;
            };
            _processors.Add(processor);
            await processor.StartProcessingAsync(stoppingToken);
        }

        await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var processor in _processors)
        {
            await processor.StopProcessingAsync(cancellationToken);
            await processor.DisposeAsync();
        }

        await base.StopAsync(cancellationToken);
    }
}
