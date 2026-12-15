using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Domain.Batches;
using PayRail.Domain.Payouts;

using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class PayoutItemConfiguration : IEntityTypeConfiguration<PayoutItem>
{
    public void Configure(EntityTypeBuilder<PayoutItem> builder)
    {
        builder.ToTable("payout_items");
        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.RecipientIdentifier).HasMaxLength(64).IsRequired();
        builder.Property<decimal>("_amount").HasColumnName("amount").HasColumnType("numeric(19,4)");
        builder.Property<string>("_currency").HasColumnName("currency").HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Ignore(x => x.Amount);
        builder.Property(x => x.ExternalReference).HasMaxLength(128);
        builder.Property(x => x.ProviderReference).HasMaxLength(128);
        builder.Property(x => x.FailureCode).HasMaxLength(64);
        builder.Property(x => x.FailureReason).HasMaxLength(PayoutItem.MaxFailureReasonLength);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.Version).IsRowVersion();

        builder.HasIndex(x => new { x.TenantId, x.BatchId, x.LineNumber }).IsUnique();
        builder.HasIndex(x => new { x.TenantId, x.BatchId, x.ExternalReference })
            .IsUnique()
            .HasFilter("external_reference IS NOT NULL");
        builder.HasIndex(x => new { x.BatchId, x.Status });
        builder.HasIndex(x => new { x.Status, x.UpdatedOnUtc });

        builder.HasOne<PayoutBatch>()
            .WithMany()
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
