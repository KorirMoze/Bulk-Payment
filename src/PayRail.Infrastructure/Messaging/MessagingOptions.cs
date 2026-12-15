namespace PayRail.Infrastructure.Messaging;

public enum BrokerKind
{
    RabbitMq,
    AzureServiceBus,
}

public sealed class MessagingOptions
{
    public const string SectionName = "Messaging";

    public BrokerKind Broker { get; set; } = BrokerKind.RabbitMq;

    /// <summary>Starts the consumer host (disable for API-only nodes).</summary>
    public bool ConsumersEnabled { get; set; } = true;

    public RabbitMqOptions RabbitMq { get; set; } = new();

    public AzureServiceBusOptions AzureServiceBus { get; set; } = new();
}

public sealed class RabbitMqOptions
{
    public string ConnectionString { get; set; } = "amqp://guest:guest@localhost:5672/";

    public string Exchange { get; set; } = "payrail.events";

    /// <summary>Queues are named <c>{QueuePrefix}.{ConsumerName}</c>.</summary>
    public string QueuePrefix { get; set; } = "payrail";

    public string DeadLetterExchange { get; set; } = "payrail.dlx";

    public string DeadLetterQueue { get; set; } = "payrail.dead-letter";

    public ushort PrefetchCount { get; set; } = 16;

    /// <summary>Quorum queue <c>x-delivery-limit</c>; beyond it a message is dead-lettered.</summary>
    public int DeliveryLimit { get; set; } = 10;

    public TimeSpan RedeliveryDelay { get; set; } = TimeSpan.FromSeconds(1);
}

public sealed class AzureServiceBusOptions
{
    public string? ConnectionString { get; set; }

    /// <summary>Topic carrying every integration event; subscriptions are named after consumers and filter on Subject.</summary>
    public string Topic { get; set; } = "payrail-events";

    public int MaxConcurrentCalls { get; set; } = 8;
}

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    public bool Enabled { get; set; } = true;

    public int BatchSize { get; set; } = 50;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(500);
}
