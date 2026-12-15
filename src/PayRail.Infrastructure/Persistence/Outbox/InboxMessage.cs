namespace PayRail.Infrastructure.Persistence.Outbox;

/// <summary>Row in <c>inbox_messages</c>; composite key (message_id, consumer_name).</summary>
public sealed class InboxMessage
{
    public Guid MessageId { get; set; }

    public required string ConsumerName { get; set; }

    public Guid? TenantId { get; set; }

    public DateTime ProcessedOnUtc { get; set; }
}
