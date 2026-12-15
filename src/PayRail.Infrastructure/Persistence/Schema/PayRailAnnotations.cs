using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PayRail.Infrastructure.Persistence.Schema;

/// <summary>
/// Model annotations for database guards that EF Core has no built-in fluent API for. They live in the EF model and the
/// model snapshot like any other annotation, so <c>dotnet ef migrations add</c> picks them up and
/// <see cref="PayRailMigrationsSqlGenerator"/> turns them into SQL.
/// </summary>
public static class PayRailAnnotationNames
{
    public const string Prefix = "PayRail:";

    /// <summary>Value: the tenant column the row-level security policy filters on.</summary>
    public const string RowLevelSecurity = Prefix + "RowLevelSecurity";

    /// <summary>Value: <c>true</c>. A trigger rejects UPDATE, DELETE and TRUNCATE.</summary>
    public const string AppendOnly = Prefix + "AppendOnly";
}

public static class PayRailEntityTypeBuilderExtensions
{
    /// <summary>
    /// Enables and forces PostgreSQL row-level security with a <c>tenant_isolation</c> policy that only exposes rows whose
    /// <paramref name="tenantColumn"/> matches the <c>app.tenant_id</c> session setting (<c>'*'</c> = trusted system scope).
    /// </summary>
    public static EntityTypeBuilder<TEntity> HasTenantRowLevelSecurity<TEntity>(this EntityTypeBuilder<TEntity> builder, string tenantColumn = "tenant_id")
        where TEntity : class =>
        builder.HasAnnotation(PayRailAnnotationNames.RowLevelSecurity, tenantColumn);

    /// <summary>Makes the table append-only for every role: UPDATE, DELETE and TRUNCATE are rejected by a trigger.</summary>
    public static EntityTypeBuilder<TEntity> IsAppendOnly<TEntity>(this EntityTypeBuilder<TEntity> builder)
        where TEntity : class =>
        builder.HasAnnotation(PayRailAnnotationNames.AppendOnly, true);
}
