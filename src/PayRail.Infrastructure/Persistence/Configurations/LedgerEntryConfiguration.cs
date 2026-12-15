using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Domain.Accounts;
using PayRail.Domain.Ledger;

using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries");
        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity().IsAppendOnly();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.EntryType).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.Amount).HasColumnType("numeric(19,4)");
        builder.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(x => x.AvailableBalanceAfter).HasColumnType("numeric(19,4)");
        builder.Property(x => x.ReservedBalanceAfter).HasColumnType("numeric(19,4)");
        builder.Property(x => x.Description).HasMaxLength(256).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.AccountId, x.OccurredOnUtc });
        builder.HasIndex(x => x.PayoutItemId);

        builder.HasOne<FundingAccount>()
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
