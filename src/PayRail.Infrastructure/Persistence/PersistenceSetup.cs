using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Tenancy;
using PayRail.Infrastructure.Persistence.Outbox;
using PayRail.Infrastructure.Persistence.Repositories;
using PayRail.Infrastructure.Persistence.Schema;

namespace PayRail.Infrastructure.Persistence;

public static class PersistenceSetup
{
    private static readonly TenantSessionInterceptor TenantInterceptor = new();

    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention()
            .ReplaceService<IRelationalAnnotationProvider, PayRailAnnotationProvider>()
            .ReplaceService<IMigrationsSqlGenerator, PayRailMigrationsSqlGenerator>()
            .AddInterceptors(TenantInterceptor)
            // Duplicate keys and xmin conflicts are expected control flow: EfUnitOfWork translates them and callers
            // log at the right level, so EF's own error logs for them are demoted.
            .ConfigureWarnings(w => w.Log(
                (CoreEventId.SaveChangesFailed, LogLevel.Debug),
                (CoreEventId.OptimisticConcurrencyException, LogLevel.Debug),
                (RelationalEventId.CommandError, LogLevel.Debug)));
    }

    /// <summary>
    /// Applies migrations with an owner/admin connection. The application role (<c>payrail_app</c>) has no DDL rights.
    /// </summary>
    public static async Task MigrateAsync(string adminConnectionString, CancellationToken cancellationToken = default)
    {
        var options = new DbContextOptionsBuilder<PayRailDbContext>();
        Configure(options, adminConnectionString);
        var system = new TenantContext();
        system.UseSystemScope();
        await using var db = new PayRailDbContext(options.Options, system);
        await db.Database.MigrateAsync(cancellationToken);
    }

    public static IServiceCollection AddPayRailPersistence(this IServiceCollection services, string connectionString)
    {
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());

        services.AddDbContext<PayRailDbContext>(options => Configure(options, connectionString));

        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IFundingAccountRepository, FundingAccountRepository>();
        services.AddScoped<IPayoutBatchRepository, PayoutBatchRepository>();
        services.AddScoped<IPayoutItemRepository, PayoutItemRepository>();
        services.AddScoped<IBulkImportChunkRepository, BulkImportChunkRepository>();
        services.AddScoped<ILedgerEntryRepository, LedgerEntryRepository>();
        services.AddScoped<IPayoutBatchStatusChangeRepository, PayoutBatchStatusChangeRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IApiKeyRepository, ApiKeyRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IOutbox, EfOutbox>();
        services.AddScoped<Application.Queries.IPayoutReadRepository, PayoutReadRepository>();
        services.AddScoped<IInbox, EfInbox>();
        return services;
    }
}
