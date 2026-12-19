using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Domain.Entities;
using PayRail.Infrastructure.Factories;
using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class PayoutBatchStatusChangeConfiguration : IEntityTypeConfiguration<PayoutBatchStatusChange>
{
    public void Configure(EntityTypeBuilder<PayoutBatchStatusChange> builder)
    {
        builder.ToTable("payout_batch_status_changes");
        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity().IsAppendOnly();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.Reason).HasMaxLength(PayoutBatchStatusChangeFactory.MaxReasonLength);

        builder.HasIndex(x => new { x.TenantId, x.BatchId, x.OccurredOnUtc });

        builder.HasOne<PayoutBatch>()
            .WithMany()
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
