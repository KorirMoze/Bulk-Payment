using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PayRail.Application.Abstractions.Tenancy;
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

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("payrail")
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

        var options = new DbContextOptionsBuilder<PayRailDbContext>();
        PersistenceSetup.Configure(options, AdminConnectionString);
        var system = new TenantContext();
        system.UseSystemScope();
        await using var db = new PayRailDbContext(options.Options, system);
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    /// <summary>Builds a root provider with persistence registered against the app role.</summary>
    public ServiceProvider BuildServices(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddPayRailPersistence(AppConnectionString);
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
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
