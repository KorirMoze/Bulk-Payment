using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.Internal;

namespace PayRail.Infrastructure.Persistence.Schema;

#pragma warning disable EF1001 // Npgsql's annotation provider is the supported base for provider-specific table annotations.

/// <summary>
/// Copies the PayRail entity annotations onto the relational table model, so EF Core's migrations differ includes them in
/// <c>CreateTable</c>/<c>AlterTable</c> operations.
/// </summary>
internal sealed class PayRailAnnotationProvider(RelationalAnnotationProviderDependencies dependencies) : NpgsqlAnnotationProvider(dependencies)
{
    public override IEnumerable<IAnnotation> For(ITable table, bool designTime)
    {
        foreach (var annotation in base.For(table, designTime))
        {
            yield return annotation;
        }

        if (!designTime)
        {
            yield break;
        }

        var entityType = table.EntityTypeMappings.Select(m => m.TypeBase).OfType<IEntityType>().FirstOrDefault(e => e.FindPrimaryKey() is not null);
        if (entityType is null)
        {
            yield break;
        }

        foreach (var name in new[] { PayRailAnnotationNames.RowLevelSecurity, PayRailAnnotationNames.AppendOnly })
        {
            if (entityType.FindAnnotation(name) is { Value: not null } annotation)
            {
                yield return new Annotation(name, annotation.Value);
            }
        }
    }
}
#pragma warning restore EF1001
