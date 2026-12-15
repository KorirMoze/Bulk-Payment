using PayRail.Application.Abstractions.Messaging;
using PayRail.Infrastructure.Messaging;

namespace PayRail.Infrastructure.Persistence.Outbox;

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
