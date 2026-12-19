using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Storage;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;
using PayRail.Infrastructure.Providers;
using PayRail.IntegrationTests.Infrastructure;
using PayRail.IntegrationTests.Ingestion;
using PayRail.Worker;

namespace PayRail.IntegrationTests.Saga;

/// <summary>Full pipeline: ingestion worker → outbox → RabbitMQ → saga consumers → finalizer.</summary>
public sealed class EndToEndSagaTests(PostgresFixture postgres, RabbitMqFixture rabbit)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(IHost Host, string Db, InMemoryFileStorage Storage)> StartHostAsync(Dictionary<string, string?> chaos)
    {
        var db = await postgres.CreateIsolatedDatabaseAsync();
        var storage = new InMemoryFileStorage();
        var prefix = "t" + Guid.NewGuid().ToString("N")[..8];
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:PayRail"] = db,
            ["Serilog:MinimumLevel:Default"] = "Warning",
            ["Messaging:Broker"] = "RabbitMq",
            ["Messaging:RabbitMq:ConnectionString"] = rabbit.ConnectionString,
            ["Messaging:RabbitMq:Exchange"] = prefix + ".events",
            ["Messaging:RabbitMq:QueuePrefix"] = prefix,
            ["Messaging:RabbitMq:DeadLetterExchange"] = prefix + ".dlx",
            ["Messaging:RabbitMq:DeadLetterQueue"] = prefix + ".dead-letter",
            ["Messaging:RabbitMq:RedeliveryDelay"] = "00:00:00.100",
            ["Outbox:PollInterval"] = "00:00:00.100",
            ["Workers:Ingestion:PollInterval"] = "00:00:00.200",
            ["Workers:Finalizer:PollInterval"] = "00:00:00.200",
            ["Providers:ChaosMock:Seed"] = "42",
            ["Providers:ChaosMock:MaxLatency"] = "00:00:00.005",
        }.Concat(chaos).ToDictionary());
        builder.Services.AddPayRailWorker(builder.Configuration);   // exactly what PayRail.Worker runs
        builder.Services.AddSingleton<IFileStorage>(storage);
        var host = builder.Build();
        await host.StartAsync(Ct);
        return (host, db, storage);
    }

    private static async Task<(Guid TenantId, Guid AccountId, Guid BatchId)> UploadAsync(IHost host, InMemoryFileStorage storage, string csv, decimal balance)
    {
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        var key = $"{tenantId:N}/{batchId:N}.csv";
        storage.Put(key, csv);
        await using var scope = host.Services.CreateTenantScope(tenantId);
        scope.ServiceProvider.GetRequiredService<IFundingAccountRepository>().Add(new FundingAccountFactory().Open(accountId, tenantId, new Money(balance, "KES")));
        scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>().Add(
            new PayoutBatchFactory().Create(batchId, tenantId, accountId, "KES", "e2e.csv", key, "KES", 7, Guid.NewGuid(), DateTime.UtcNow));
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return (tenantId, accountId, batchId);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Condition not met within {timeout}.");
            }

            await Task.Delay(200, Ct);
        }
    }

    [Fact]
    public async Task Batch_flows_through_the_saga_and_finalizes_with_a_reconciled_ledger()
    {
        var (host, db, storage) = await StartHostAsync(new()
        {
            ["Providers:ChaosMock:SettledWeight"] = "0.7",
            ["Providers:ChaosMock:RejectedWeight"] = "0.3",
            ["Providers:ChaosMock:AcceptedWeight"] = "0",
            ["Providers:ChaosMock:UnknownWeight"] = "0",
        });
        using var _ = host;
        var csv = IngestionHarness.BuildCsv(40, amount: i => (i * 3).ToString(System.Globalization.CultureInfo.InvariantCulture), overrideRow: i => i == 13 ? "bad-row" : null);
        var (_, accountId, batchId) = await UploadAsync(host, storage, csv, balance: 10_000m);

        await WaitUntilAsync(async () => await postgres.ScalarAsync<string>($"SELECT status FROM payout_batches WHERE id = '{batchId}'", db) is "Completed" or "PartiallyFailed" or "Failed", TimeSpan.FromSeconds(60));

        var succeededTotal = await postgres.ScalarAsync<decimal>($"SELECT COALESCE(SUM(amount), 0) FROM payout_items WHERE batch_id = '{batchId}' AND status = 'Succeeded'", db);
        Assert.Equal(40L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE batch_id = '{batchId}' AND status IN ('Succeeded', 'Failed')", db));
        Assert.Equal(0m, await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'", db));
        Assert.Equal(10_000m - succeededTotal, await postgres.ScalarAsync<decimal>($"SELECT available_balance FROM funding_accounts WHERE id = '{accountId}'", db));
        Assert.Equal("PartiallyFailed", await postgres.ScalarAsync<string>($"SELECT status FROM payout_batches WHERE id = '{batchId}'", db));
        // The batch was seeded straight into the table, so its timeline starts at ingestion.
        Assert.Equal("Uploaded>Ingesting,Ingesting>Processing,Processing>PartiallyFailed", await postgres.StatusHistoryAsync(batchId, db));
        var chaos = host.Services.GetRequiredService<ChaosMockProvider>();
        Assert.Equal(39, chaos.Calls);
        Assert.Equal(await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE batch_id = '{batchId}' AND status = 'Succeeded'", db), chaos.ExecutedPayouts);
        await AssertReconcilesAsync(db, accountId);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Unknown_outcomes_keep_funds_reserved_and_items_processing()
    {
        var (host, db, storage) = await StartHostAsync(new()
        {
            ["Providers:ChaosMock:SettledWeight"] = "0",
            ["Providers:ChaosMock:RejectedWeight"] = "0",
            ["Providers:ChaosMock:AcceptedWeight"] = "0",
            ["Providers:ChaosMock:UnknownWeight"] = "1",
        });
        using var _ = host;
        var (_, accountId, batchId) = await UploadAsync(host, storage, IngestionHarness.BuildCsv(10, amount: _ => "100"), balance: 5_000m);

        await WaitUntilAsync(async () => await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE batch_id = '{batchId}' AND status = 'Processing'", db) == 10, TimeSpan.FromSeconds(60));
        await Task.Delay(1_000, Ct);

        Assert.Equal(0L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE batch_id = '{batchId}' AND status = 'Failed'", db));
        Assert.Equal(1_000m, await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'", db));
        Assert.Equal(0L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM outbox_messages WHERE type = 'PayoutItemFailedEvent'", db));
        Assert.Equal("Processing", await postgres.ScalarAsync<string>($"SELECT status FROM payout_batches WHERE id = '{batchId}'", db));
        await AssertReconcilesAsync(db, accountId);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Reconciliation_resolves_unknown_outcomes_without_paying_twice()
    {
        var (host, db, storage) = await StartHostAsync(new()
        {
            ["Providers:ChaosMock:SettledWeight"] = "0",
            ["Providers:ChaosMock:RejectedWeight"] = "0",
            ["Providers:ChaosMock:AcceptedWeight"] = "0",
            ["Providers:ChaosMock:UnknownWeight"] = "1",
            ["Providers:ChaosMock:UnknownPaidRatio"] = "0.5",
            ["Reconciliation:StuckThreshold"] = "00:00:01",
            ["Reconciliation:PollInterval"] = "00:00:00.500",
        });
        using var _ = host;
        var (_, accountId, batchId) = await UploadAsync(host, storage, IngestionHarness.BuildCsv(20, amount: _ => "50"), balance: 5_000m);

        await WaitUntilAsync(async () => await postgres.ScalarAsync<string>($"SELECT status FROM payout_batches WHERE id = '{batchId}'", db) is "Completed" or "PartiallyFailed" or "Failed", TimeSpan.FromSeconds(60));

        var chaos = host.Services.GetRequiredService<ChaosMockProvider>();
        var succeeded = await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE batch_id = '{batchId}' AND status = 'Succeeded'", db);
        Assert.Equal(20, chaos.Calls);
        Assert.Equal(chaos.ExecutedPayouts, succeeded);
        Assert.Equal(0m, await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'", db));
        Assert.Equal(5_000m - (succeeded * 50m), await postgres.ScalarAsync<decimal>($"SELECT available_balance FROM funding_accounts WHERE id = '{accountId}'", db));
        await AssertReconcilesAsync(db, accountId);
        await host.StopAsync(Ct);
    }

    private async Task AssertReconcilesAsync(string db, Guid accountId)
    {
        var ledgerReserved = await postgres.ScalarAsync<decimal>($"""
            SELECT COALESCE(SUM(CASE entry_type WHEN 'ReservationHold' THEN amount ELSE -amount END), 0)
            FROM ledger_entries WHERE account_id = '{accountId}'
            """, db);
        Assert.Equal(await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'", db), ledgerReserved);
    }
}
