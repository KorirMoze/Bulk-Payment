using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Messaging;

namespace PayRail.Infrastructure.Messaging.AzureServiceBus;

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
