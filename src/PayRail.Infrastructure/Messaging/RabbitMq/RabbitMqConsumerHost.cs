using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayRail.Infrastructure.Messaging.RabbitMq;

/// <summary>
/// One quorum queue + channel per consumer. Ack on success; on failure wait briefly and nack with requeue.
/// The queue's delivery limit dead-letters poison messages to <c>payrail.dead-letter</c>.
/// </summary>
internal sealed class RabbitMqConsumerHost(
    RabbitMqConnectionProvider connections,
    InboundMessageDispatcher dispatcher,
    ILogger<RabbitMqConsumerHost> logger) : BackgroundService
{
    private readonly List<IChannel> _channels = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connection = await ConnectWithRetryAsync(stoppingToken);
        foreach (var registration in InboundMessageDispatcher.Registrations)
        {
            var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
            await channel.BasicQosAsync(0, connections.Options.PrefetchCount, global: false, stoppingToken);
            _channels.Add(channel);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += async (_, delivery) =>
            {
                string? traceParent = null;
                if (delivery.BasicProperties.Headers?.TryGetValue("traceparent", out var raw) == true && raw is byte[] bytes)
                {
                    traceParent = Encoding.UTF8.GetString(bytes);
                }

                try
                {
                    await dispatcher.DispatchAsync(registration, delivery.Body, traceParent, stoppingToken);
                    await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Message {MessageId} for {Consumer} will be redelivered", delivery.BasicProperties.MessageId, registration.ConsumerName);
                    await Task.Delay(connections.Options.RedeliveryDelay, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
                }
            };

            await channel.BasicConsumeAsync(connections.QueueName(registration.ConsumerName), autoAck: false, consumer, stoppingToken);
            logger.LogInformation("Consuming {EventType} with {Consumer}", registration.EventType, registration.ConsumerName);
        }

        await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task<IConnection> ConnectWithRetryAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await connections.GetConnectionAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "RabbitMQ not reachable (attempt {Attempt}); retrying", attempt);
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, attempt * 2)), stoppingToken);
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        foreach (var channel in _channels)
        {
            await channel.DisposeAsync();
        }
    }
}
