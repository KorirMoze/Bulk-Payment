using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Query;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.Internal;
using Npgsql.EntityFrameworkCore.PostgreSQL.Migrations;

namespace PayRail.Infrastructure.Persistence.Schema;

#pragma warning disable EF1001 // INpgsqlSingletonOptions is required by the Npgsql generator's constructor.

/// <summary>
/// Emits the SQL for <see cref="PayRailAnnotationNames"/> table annotations when migrations run, so migration files stay
/// purely generated: <c>CreateTable(...).Annotation("PayRail:RowLevelSecurity", "tenant_id")</c>.
/// </summary>
internal sealed class PayRailMigrationsSqlGenerator(
    MigrationsSqlGeneratorDependencies dependencies,
    INpgsqlSingletonOptions npgsqlOptions,
    IQuerySqlGeneratorFactory querySqlGeneratorFactory)
    : NpgsqlMigrationsSqlGenerator(dependencies, npgsqlOptions, querySqlGeneratorFactory)
{
    private const string PolicyName = "tenant_isolation";

    protected override void Generate(CreateTableOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        base.Generate(operation, model, builder, terminate);

        if (operation[PayRailAnnotationNames.RowLevelSecurity] is string tenantColumn)
        {
            EnableRowLevelSecurity(operation.Name, operation.Schema, tenantColumn, builder);
        }

        if (IsAppendOnly(operation[PayRailAnnotationNames.AppendOnly]))
        {
            CreateAppendOnlyTriggers(operation.Name, operation.Schema, builder);
        }
    }

    protected override void Generate(AlterTableOperation operation, IModel? model, MigrationCommandListBuilder builder)
    {
        base.Generate(operation, model, builder);

        var oldColumn = operation.OldTable[PayRailAnnotationNames.RowLevelSecurity] as string;
        var newColumn = operation[PayRailAnnotationNames.RowLevelSecurity] as string;
        if (oldColumn != newColumn)
        {
            if (oldColumn is not null)
            {
                DisableRowLevelSecurity(operation.Name, operation.Schema, builder);
            }

            if (newColumn is not null)
            {
                EnableRowLevelSecurity(operation.Name, operation.Schema, newColumn, builder);
            }
        }

        var wasAppendOnly = IsAppendOnly(operation.OldTable[PayRailAnnotationNames.AppendOnly]);
        var isAppendOnly = IsAppendOnly(operation[PayRailAnnotationNames.AppendOnly]);
        if (isAppendOnly && !wasAppendOnly)
        {
            CreateAppendOnlyTriggers(operation.Name, operation.Schema, builder);
        }
        else if (wasAppendOnly && !isAppendOnly)
        {
            DropAppendOnlyTriggers(operation.Name, operation.Schema, builder);
        }
    }

    protected override void Generate(DropTableOperation operation, IModel? model, MigrationCommandListBuilder builder, bool terminate = true)
    {
        base.Generate(operation, model, builder, terminate);

        // Policies and triggers go with the table; the trigger function does not.
        builder.Append("DROP FUNCTION IF EXISTS ").Append(FunctionName(operation.Name, operation.Schema)).AppendLine("();");
        builder.EndCommand();
    }

    private void EnableRowLevelSecurity(string table, string? schema, string tenantColumn, MigrationCommandListBuilder builder)
    {
        var name = Table(table, schema);
        var predicate = $"current_setting('app.tenant_id', true) IN ('*', {Identifier(tenantColumn)}::text)";
        builder.AppendLine($"ALTER TABLE {name} ENABLE ROW LEVEL SECURITY;");
        builder.AppendLine($"ALTER TABLE {name} FORCE ROW LEVEL SECURITY;");
        builder.AppendLine($"CREATE POLICY {PolicyName} ON {name} USING ({predicate}) WITH CHECK ({predicate});");
        builder.EndCommand();
    }

    private void DisableRowLevelSecurity(string table, string? schema, MigrationCommandListBuilder builder)
    {
        var name = Table(table, schema);
        builder.AppendLine($"DROP POLICY IF EXISTS {PolicyName} ON {name};");
        builder.AppendLine($"ALTER TABLE {name} NO FORCE ROW LEVEL SECURITY;");
        builder.AppendLine($"ALTER TABLE {name} DISABLE ROW LEVEL SECURITY;");
        builder.EndCommand();
    }

    private void CreateAppendOnlyTriggers(string table, string? schema, MigrationCommandListBuilder builder)
    {
        var function = FunctionName(table, schema);
        var name = Table(table, schema);
        builder.AppendLine($"CREATE OR REPLACE FUNCTION {function}() RETURNS trigger LANGUAGE plpgsql AS $$");
        builder.AppendLine("BEGIN");
        builder.AppendLine($"    RAISE EXCEPTION '{table} is append-only: % is not allowed', TG_OP USING ERRCODE = 'insufficient_privilege';");
        builder.AppendLine("END;");
        builder.AppendLine("$$;");
        builder.EndCommand();
        builder.AppendLine($"CREATE TRIGGER {Identifier($"trg_{table}_append_only")} BEFORE UPDATE OR DELETE ON {name} FOR EACH ROW EXECUTE FUNCTION {function}();");
        builder.EndCommand();
        builder.AppendLine($"CREATE TRIGGER {Identifier($"trg_{table}_no_truncate")} BEFORE TRUNCATE ON {name} FOR EACH STATEMENT EXECUTE FUNCTION {function}();");
        builder.EndCommand();
    }

    private void DropAppendOnlyTriggers(string table, string? schema, MigrationCommandListBuilder builder)
    {
        var name = Table(table, schema);
        builder.AppendLine($"DROP TRIGGER IF EXISTS {Identifier($"trg_{table}_append_only")} ON {name};");
        builder.AppendLine($"DROP TRIGGER IF EXISTS {Identifier($"trg_{table}_no_truncate")} ON {name};");
        builder.AppendLine($"DROP FUNCTION IF EXISTS {FunctionName(table, schema)}();");
        builder.EndCommand();
    }

    private static bool IsAppendOnly(object? value) => value is true || (value is string s && bool.TryParse(s, out var b) && b);

    private string Table(string table, string? schema) => Dependencies.SqlGenerationHelper.DelimitIdentifier(table, schema);

    private string Identifier(string name) => Dependencies.SqlGenerationHelper.DelimitIdentifier(name);

    private string FunctionName(string table, string? schema) =>
        Dependencies.SqlGenerationHelper.DelimitIdentifier($"{table}_reject_mutation", schema);
}
#pragma warning restore EF1001
