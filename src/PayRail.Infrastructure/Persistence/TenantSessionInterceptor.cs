using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace PayRail.Infrastructure.Persistence;

/// <summary>
/// Pushes the scope's tenant into the PostgreSQL session (<c>SET app.tenant_id</c>) every time a connection
/// is opened, so row-level security policies see it. Npgsql resets session state when a pooled connection
/// is returned, and the value is set again on every open.
/// </summary>
internal sealed class TenantSessionInterceptor : DbConnectionInterceptor
{
    private const string Sql = "SELECT set_config('app.tenant_id', @tenant, false)";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateCommand(connection, eventData);
        command?.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var command = CreateCommand(connection, eventData);
        if (command is not null)
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static DbCommand? CreateCommand(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (eventData.Context is not PayRailDbContext context)
        {
            return null;
        }

        var command = connection.CreateCommand();
        command.CommandText = Sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant";
        parameter.Value = context.TenantSessionValue;
        command.Parameters.Add(parameter);
        return command;
    }
}
