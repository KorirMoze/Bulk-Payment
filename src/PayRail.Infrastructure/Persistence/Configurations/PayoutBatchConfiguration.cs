using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Domain.Entities;

using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class PayoutBatchConfiguration : IEntityTypeConfiguration<PayoutBatch>
{
    public void Configure(EntityTypeBuilder<PayoutBatch> builder)
    {
        builder.ToTable("payout_batches");
        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.StorageKey).HasMaxLength(512).IsRequired();
        builder.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.TotalAmount).HasColumnType("numeric(19,4)");
        builder.Property(x => x.Version).IsRowVersion();
        builder.Ignore(x => x.Total);

        builder.HasIndex(x => new { x.TenantId, x.SourceAccountId, x.CreatedOnUtc });
        builder.HasIndex(x => new { x.Status, x.CreatedOnUtc });

        // Batch list, newest first across all accounts, keyset-paged on (created_on_utc, id).
        builder.HasIndex(x => new { x.TenantId, x.CreatedOnUtc, x.Id });

        builder.HasOne<FundingAccount>()
            .WithMany()
            .HasForeignKey(x => x.SourceAccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
