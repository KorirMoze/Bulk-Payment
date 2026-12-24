using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayRail.Application.Identity;
using PayRail.Domain.Entities;
using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(x => x.Id);
        builder.HasTenantRowLevelSecurity();
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.TenantId).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(IdentityRules.MaxEmailLength);
        builder.Property(x => x.DisplayName).HasMaxLength(IdentityRules.MaxNameLength).IsRequired();
        builder.Property(x => x.PasswordHash).HasMaxLength(256);

        // Stored as text[] of role names, so the table reads well and enum numbers never matter.
        builder.PrimitiveCollection(x => x.Roles).ElementType(e => e.HasConversion<string>()).IsRequired();

        builder.Property(x => x.Version).IsRowVersion();

        // Unique across tenants: sign-in looks a person up by email before the tenant is known.
        builder.HasIndex(x => x.Email).IsUnique().HasFilter("email IS NOT NULL");
        builder.HasIndex(x => new { x.TenantId, x.DisplayName });
    }
}
