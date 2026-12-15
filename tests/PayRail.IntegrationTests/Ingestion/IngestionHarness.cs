using Microsoft.Extensions.DependencyInjection;
using PayRail.Application;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Storage;
using PayRail.Application.Ingestion;
using PayRail.Domain.Entities;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Ingestion;

public sealed class IngestionHarness : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    public IngestionHarness(PostgresFixture postgres)
    {
        _services = postgres.BuildServices(services =>
        {
            services.AddPayRailPayoutProcessing();
            services.AddSingleton<IFileStorage>(Storage);
        });
    }

    public InMemoryFileStorage Storage { get; } = new();

    public IServiceProvider Services => _services;

    public async Task<(Guid TenantId, Guid AccountId, Guid BatchId)> SeedAsync(string csv, decimal balance, int chunkSize, string currency = "KES")
    {
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var key = $"{tenantId:N}/{batchId:N}.csv";
        Storage.Put(key, csv);

        await using var scope = _services.CreateTenantScope(tenantId);
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<IFundingAccountRepository>().Add(new FundingAccountFactory().Open(accountId, tenantId, new Money(balance, currency)));
        sp.GetRequiredService<IPayoutBatchRepository>().Add(
            new PayoutBatchFactory().Create(batchId, tenantId, accountId, currency, "payouts.csv", key, currency, chunkSize, Guid.NewGuid(), DateTime.UtcNow));
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return (tenantId, accountId, batchId);
    }

    public async Task<IngestionOutcome> IngestAsync(Guid tenantId, Guid batchId)
    {
        await using var scope = _services.CreateTenantScope(tenantId);
        return await scope.ServiceProvider.GetRequiredService<BatchIngestionService>().IngestAsync(batchId, TestContext.Current.CancellationToken);
    }

    public async Task<PayoutBatch> GetBatchAsync(Guid tenantId, Guid batchId)
    {
        await using var scope = _services.CreateTenantScope(tenantId);
        return (await scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>().GetAsync(batchId, TestContext.Current.CancellationToken))!;
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    public static string BuildCsv(int rows, Func<int, string>? amount = null, Func<int, string?>? reference = null, Func<int, string?>? overrideRow = null)
    {
        var builder = new System.Text.StringBuilder("recipient_identifier,amount,currency,external_reference\n");
        for (var i = 1; i <= rows; i++)
        {
            builder.Append(overrideRow?.Invoke(i) ?? $"2547{i:D8},{amount?.Invoke(i) ?? "10.00"},KES,{reference?.Invoke(i) ?? $"REF-{i}"}").Append('\n');
        }

        return builder.ToString();
    }
}
