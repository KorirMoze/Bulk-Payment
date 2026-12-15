using System.Diagnostics;
using System.Text;
using PayRail.Application.Abstractions.Messaging;
using RabbitMQ.Client;

namespace PayRail.Infrastructure.Messaging.RabbitMq;

/// <summary>Publishes to the topic exchange with publisher confirms; routing key = event type.</summary>
internal sealed class RabbitMqPublisher(RabbitMqConnectionProvider connections) : IMessageBrokerPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;

    public async Task PublishAsync(OutboundMessage message, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var channel = await GetChannelAsync(cancellationToken);
            var properties = new BasicProperties
            {
                MessageId = message.MessageId.ToString("D"),
                CorrelationId = message.CorrelationId.ToString("D"),
                Type = message.Type,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(new DateTimeOffset(message.OccurredOnUtc).ToUnixTimeSeconds()),
                Headers = new Dictionary<string, object?>
                {
                    ["tenant-id"] = message.TenantId?.ToString("D"),
                    ["traceparent"] = Activity.Current?.Id,
                },
            };

            await channel.BasicPublishAsync(
                connections.Options.Exchange,
                message.Type,
                mandatory: false,
                properties,
                Encoding.UTF8.GetBytes(message.Payload),
                cancellationToken);
        }
        catch
        {
            if (_channel is not null)
            {
                await _channel.DisposeAsync();
                _channel = null;
            }

            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IChannel> GetChannelAsync(CancellationToken cancellationToken)
    {
        if (_channel is { IsOpen: true })
        {
            return _channel;
        }

        var connection = await connections.GetConnectionAsync(cancellationToken);
        _channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        return _channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }

        _gate.Dispose();
    }
}
