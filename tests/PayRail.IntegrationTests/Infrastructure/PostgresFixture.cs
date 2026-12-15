using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PayRail.Application.Tenancy;
using PayRail.Infrastructure;
using PayRail.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PayRail.IntegrationTests.Infrastructure.PostgresFixture))]

namespace PayRail.IntegrationTests.Infrastructure;

/// <summary>
/// One PostgreSQL 17 container per test run. Migrations run as the superuser; the application connects as the
/// least-privilege <c>payrail_app</c> role so that row-level security is actually enforced (superusers bypass RLS).
/// Tests isolate themselves with fresh tenants/accounts instead of truncating (the ledger refuses TRUNCATE).
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string AppRole = "payrail_app";
    private const string AppPassword = "payrail_app_pw";

    // Every test gets its own database, and therefore its own connection pool, and test classes run in parallel with
    // their hosts' workers polling. The default of 100 connections is too tight for the whole suite.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("payrail")
        .WithCommand("-c", "max_connections=500")
        .Build();

    public string AdminConnectionString => _container.GetConnectionString();

    public string AppConnectionString => new NpgsqlConnectionStringBuilder(AdminConnectionString)
    {
        Username = AppRole,
        Password = AppPassword,
    }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await using (var connection = new NpgsqlConnection(AdminConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                $"CREATE ROLE {AppRole} LOGIN PASSWORD '{AppPassword}' NOSUPERUSER NOBYPASSRLS;", connection);
            await command.ExecuteNonQueryAsync();
        }

        await MigrateAsync(AdminConnectionString);
    }

    /// <summary>
    /// Creates a fresh, migrated database. Used by tests that need the global outbox to themselves.
    /// Returns the app-role connection string.
    /// </summary>
    public async Task<string> CreateIsolatedDatabaseAsync()
    {
        var name = "payrail_" + Guid.NewGuid().ToString("N")[..12];
        await using (var connection = new NpgsqlConnection(AdminConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE {name};", connection);
            await command.ExecuteNonQueryAsync();
        }

        var admin = new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = name }.ConnectionString;
        await MigrateAsync(admin);
        return new NpgsqlConnectionStringBuilder(AppConnectionString) { Database = name }.ConnectionString;
    }

    public static string ToAdmin(string appConnectionString, string adminConnectionString) =>
        new NpgsqlConnectionStringBuilder(adminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(appConnectionString).Database,
        }.ConnectionString;

    /// <summary>Same per-database grants as deploy/postgres/init/01-app-role.sql (default privileges are per database).</summary>
    private static async Task GrantAppRoleAsync(string adminConnectionString)
    {
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"""
            GRANT USAGE ON SCHEMA public TO {AppRole};
            ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE ON TABLES TO {AppRole};
            """, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task MigrateAsync(string connectionString)
    {
        await GrantAppRoleAsync(connectionString);
        var options = new DbContextOptionsBuilder<PayRailDbContext>();
        PersistenceSetup.Configure(options, connectionString);
        var system = new TenantContext();
        system.UseSystemScope();
        await using var db = new PayRailDbContext(options.Options, system);
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>Builds a root provider with persistence registered against the app role.</summary>
    public ServiceProvider BuildServices(Action<IServiceCollection>? configure = null, string? appConnectionString = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddPayRailPersistence(appConnectionString ?? AppConnectionString);
        services.AddPayRailEntityFactories();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public async Task<T> ScalarAsync<T>(string sql, string? appConnectionString = null)
    {
        await using var connection = new NpgsqlConnection(appConnectionString is null ? AdminConnectionString : ToAdmin(appConnectionString, AdminConnectionString));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }
}

public static class ServiceProviderTenantExtensions
{
    public static AsyncServiceScope CreateTenantScope(this IServiceProvider provider, Guid tenantId)
    {
        var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(tenantId);
        return scope;
    }

    public static AsyncServiceScope CreateSystemScope(this IServiceProvider provider)
    {
        var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope();
        return scope;
    }
}
