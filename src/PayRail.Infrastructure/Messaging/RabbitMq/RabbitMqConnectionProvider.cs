using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace PayRail.Infrastructure.Messaging.RabbitMq;

/// <summary>One long-lived connection per process; declares the topology on first use.</summary>
internal sealed class RabbitMqConnectionProvider(IOptions<MessagingOptions> options) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;

    public RabbitMqOptions Options => options.Value.RabbitMq;

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            var factory = new ConnectionFactory
            {
                Uri = new Uri(Options.ConnectionString),
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
                ClientProvidedName = "payrail-bulk-payout-engine",
            };
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            await DeclareTopologyAsync(_connection, cancellationToken);
            return _connection;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DeclareTopologyAsync(IConnection connection, CancellationToken cancellationToken)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(Options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(Options.DeadLetterExchange, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            Options.DeadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" },
            cancellationToken: cancellationToken);
        await channel.QueueBindAsync(Options.DeadLetterQueue, Options.DeadLetterExchange, string.Empty, cancellationToken: cancellationToken);

        foreach (var registration in InboundMessageDispatcher.Registrations)
        {
            var queue = QueueName(registration.ConsumerName);
            await channel.QueueDeclareAsync(
                queue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-queue-type"] = "quorum",
                    ["x-delivery-limit"] = Options.DeliveryLimit,
                    ["x-dead-letter-exchange"] = Options.DeadLetterExchange,
                },
                cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queue, Options.Exchange, registration.EventType, cancellationToken: cancellationToken);
        }
    }

    public string QueueName(string consumerName) => $"{Options.QueuePrefix}.{consumerName}";

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _gate.Dispose();
    }
}
