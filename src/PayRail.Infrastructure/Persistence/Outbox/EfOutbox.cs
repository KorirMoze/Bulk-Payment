using PayRail.Application.Abstractions.Messaging;
using PayRail.Contracts;
using PayRail.Infrastructure.Messaging;

namespace PayRail.Infrastructure.Persistence.Outbox;

internal sealed class EfOutbox(PayRailDbContext dbContext) : IOutbox
{
    public void Add(ITenantScopedEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        dbContext.OutboxMessages.Add(new OutboxMessage
        {
            Id = integrationEvent.EventId,
            TenantId = integrationEvent.TenantId,
            Type = IntegrationEventSerializer.GetTypeName(integrationEvent.GetType()),
            Payload = IntegrationEventSerializer.Serialize(integrationEvent),
            CorrelationId = integrationEvent.CorrelationId,
            OccurredOnUtc = integrationEvent.OccurredOnUtc,
        });
    }
}

internal sealed class EfInbox(PayRailDbContext dbContext, TimeProvider timeProvider) : IInbox
{
    public void Add(Guid messageId, string consumerName, Guid? tenantId)
    {
        dbContext.InboxMessages.Add(new InboxMessage
        {
            MessageId = messageId,
            ConsumerName = consumerName,
            TenantId = tenantId,
            ProcessedOnUtc = timeProvider.GetUtcNow().UtcDateTime,
        });
    }
}
