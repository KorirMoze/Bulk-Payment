namespace PayRail.Application.Abstractions.Messaging;

/// <summary>Stages an <c>inbox_messages</c> row (composite key message id + consumer name) for deduplication.</summary>
public interface IInbox
{
    void Add(Guid messageId, string consumerName, Guid? tenantId);
}
