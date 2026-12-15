using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Services;
using PayRail.IntegrationTests.Infrastructure;
using PayRail.IntegrationTests.Ingestion;

namespace PayRail.IntegrationTests.Saga;

public sealed class ConcurrentCompensationTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Duplicate_failed_events_delivered_concurrently_credit_once()
    {
        await using var harness = new IngestionHarness(postgres);
        var (tenantId, accountId, batchId) = await harness.SeedAsync(IngestionHarness.BuildCsv(1, amount: _ => "250.00"), balance: 1_000m, chunkSize: 10);
        await harness.IngestAsync(tenantId, batchId);
        var itemId = DeterministicId.ForPayoutItem(batchId, 1);

        await using (var scope = harness.Services.CreateTenantScope(tenantId))
        {
            var item = (await scope.ServiceProvider.GetRequiredService<IPayoutItemRepository>().GetAsync(itemId, Ct))!;
            PayoutItemStateService.MarkProcessing(item, DateTime.UtcNow);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        var failed = new PayoutItemFailedEvent(DeterministicId.ForPayoutFailed(itemId), Guid.NewGuid(), DateTime.UtcNow, tenantId, itemId, "INVALID_RECIPIENT", "Unknown MSISDN");

        await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            await using var scope = harness.Services.CreateTenantScope(tenantId);
            await scope.ServiceProvider.GetRequiredService<IIntegrationEventConsumer<PayoutItemFailedEvent>>().ConsumeAsync(failed, Ct);
        }));

        Assert.Equal(1_000m, await postgres.ScalarAsync<decimal>($"SELECT available_balance FROM funding_accounts WHERE id = '{accountId}'"));
        Assert.Equal(0m, await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'"));
        Assert.Equal(1L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM ledger_entries WHERE account_id = '{accountId}' AND entry_type = 'CompensationCredit'"));
        Assert.Equal("Failed", await postgres.ScalarAsync<string>($"SELECT status FROM payout_items WHERE id = '{itemId}'"));
        await postgres.AssertReconcilesAsync(accountId);
    }

    [Fact]
    public async Task Concurrent_settlements_of_different_items_on_one_account_all_apply()
    {
        await using var harness = new IngestionHarness(postgres);
        var (tenantId, accountId, batchId) = await harness.SeedAsync(IngestionHarness.BuildCsv(12, amount: _ => "10.00"), balance: 1_000m, chunkSize: 50);
        await harness.IngestAsync(tenantId, batchId);
        var itemIds = Enumerable.Range(1, 12).Select(i => DeterministicId.ForPayoutItem(batchId, i)).ToList();
        await using (var scope = harness.Services.CreateTenantScope(tenantId))
        {
            foreach (var id in itemIds)
            {
                PayoutItemStateService.MarkProcessing((await scope.ServiceProvider.GetRequiredService<IPayoutItemRepository>().GetAsync(id, Ct))!, DateTime.UtcNow);
            }

            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        // Every settlement contends on the same account row (xmin): conflicts must be retried, not lost.
        await Task.WhenAll(itemIds.Select(async id =>
        {
            var e = new PayoutItemSucceededEvent(DeterministicId.ForPayoutSucceeded(id), Guid.NewGuid(), DateTime.UtcNow, tenantId, id, $"REF-{id:N}");
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await using var scope = harness.Services.CreateTenantScope(tenantId);
                    await scope.ServiceProvider.GetRequiredService<IIntegrationEventConsumer<PayoutItemSucceededEvent>>().ConsumeAsync(e, Ct);
                    return;
                }
                catch (ConcurrencyConflictException) when (attempt < 10)
                {
                    // Broker redelivery after the consumer's own 3 attempts.
                }
            }
        }));

        Assert.Equal(880m, await postgres.ScalarAsync<decimal>($"SELECT available_balance FROM funding_accounts WHERE id = '{accountId}'"));
        Assert.Equal(0m, await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'"));
        Assert.Equal(12L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM ledger_entries WHERE account_id = '{accountId}' AND entry_type = 'DisbursementSettlement'"));
        await postgres.AssertReconcilesAsync(accountId);
    }
}
