using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Infrastructure.Persistence.Outbox;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("inbox_messages");
        builder.HasKey(x => new { x.MessageId, x.ConsumerName });
        builder.Property(x => x.ConsumerName).HasMaxLength(128);
        builder.HasIndex(x => x.TenantId);
    }
}
