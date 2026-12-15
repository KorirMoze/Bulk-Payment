using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Domain.Accounts;

using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class FundingAccountConfiguration : IEntityTypeConfiguration<FundingAccount>
{
    public void Configure(EntityTypeBuilder<FundingAccount> builder)
    {
        builder.ToTable("funding_accounts", t =>
            t.HasCheckConstraint("ck_funding_accounts_balances_non_negative", "available_balance >= 0 AND reserved_balance >= 0"));

        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.HasIndex(x => x.TenantId);
        builder.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(x => x.AvailableBalance).HasColumnType("numeric(19,4)");
        builder.Property(x => x.ReservedBalance).HasColumnType("numeric(19,4)");
        builder.Property(x => x.Version).IsRowVersion();
        builder.Ignore(x => x.Available);
        builder.Ignore(x => x.Reserved);
    }
}
