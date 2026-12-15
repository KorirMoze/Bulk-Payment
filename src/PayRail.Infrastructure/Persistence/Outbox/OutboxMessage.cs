namespace PayRail.Infrastructure.Persistence.Outbox;

/// <summary>Row in <c>outbox_messages</c>. <see cref="Id"/> equals the integration event's <c>EventId</c>.</summary>
public sealed class OutboxMessage
{
    public const int MaxErrorLength = 2_000;
    public const int MaxRetries = 10;

    public Guid Id { get; set; }

    public Guid? TenantId { get; set; }

    public required string Type { get; set; }

    public required string Payload { get; set; }

    public Guid CorrelationId { get; set; }

    public DateTime OccurredOnUtc { get; set; }

    public DateTime? ProcessedOnUtc { get; set; }

    public int RetryCount { get; set; }

    public string? LastError { get; set; }

    public void RecordFailure(string error)
    {
        RetryCount++;
        LastError = error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];
    }
}

/// <summary>Row in <c>inbox_messages</c>; composite key (message_id, consumer_name).</summary>
public sealed class InboxMessage
{
    public Guid MessageId { get; set; }

    public required string ConsumerName { get; set; }

    public Guid? TenantId { get; set; }

    public DateTime ProcessedOnUtc { get; set; }
}
