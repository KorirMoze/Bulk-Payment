using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Infrastructure.Persistence.Outbox;
using PayRail.Infrastructure.Persistence.Repositories;

namespace PayRail.Infrastructure.Persistence;

public static class PersistenceSetup
{
    private static readonly TenantSessionInterceptor TenantInterceptor = new();

    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history"))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(TenantInterceptor);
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
        services.AddScoped<IOutbox, EfOutbox>();
        services.AddScoped<IInbox, EfInbox>();
        return services;
    }
}
