using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;
using PayRail.Infrastructure.Persistence;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Persistence;

public sealed class PersistenceGuardTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(ServiceProvider Services, Guid TenantId, Guid AccountId)> SeedAccountAsync(decimal balance = 1_000m)
    {
        var services = postgres.BuildServices();
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        await using var scope = services.CreateTenantScope(tenantId);
        scope.ServiceProvider.GetRequiredService<IFundingAccountRepository>()
            .Add(new FundingAccountFactory().Open(accountId, tenantId, new Money(balance, "KES")));
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return (services, tenantId, accountId);
    }

    [Fact]
    public async Task Other_tenant_cannot_see_rows_even_without_query_filters()
    {
        var (services, _, accountId) = await SeedAccountAsync();
        await using var _ = services;

        await using var other = services.CreateTenantScope(Guid.NewGuid());
        var db = other.ServiceProvider.GetRequiredService<PayRailDbContext>();

        Assert.Null(await other.ServiceProvider.GetRequiredService<IFundingAccountRepository>().GetAsync(accountId, Ct));
        // Bypass EF Core filters: PostgreSQL RLS must still hide the row.
        Assert.False(await db.FundingAccounts.IgnoreQueryFilters().AnyAsync(a => a.Id == accountId, Ct));
    }

    [Fact]
    public async Task Owning_tenant_and_system_scope_see_the_row()
    {
        var (services, tenantId, accountId) = await SeedAccountAsync();
        await using var _ = services;

        await using (var owner = services.CreateTenantScope(tenantId))
        {
            Assert.NotNull(await owner.ServiceProvider.GetRequiredService<IFundingAccountRepository>().GetAsync(accountId, Ct));
        }

        await using var system = services.CreateSystemScope();
        Assert.NotNull(await system.ServiceProvider.GetRequiredService<IFundingAccountRepository>().GetAsync(accountId, Ct));
    }

    [Fact]
    public async Task Rls_rejects_writing_a_row_for_another_tenant()
    {
        await using var services = postgres.BuildServices();
        await using var scope = services.CreateTenantScope(Guid.NewGuid());
        scope.ServiceProvider.GetRequiredService<IFundingAccountRepository>()
            .Add(new FundingAccountFactory().Open(Guid.NewGuid(), Guid.NewGuid(), new Money(1m, "KES")));

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));
        Assert.Contains("row-level security", ex.InnerException!.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ledger_entries_reject_update_and_delete()
    {
        var (services, tenantId, accountId) = await SeedAccountAsync();
        await using var _ = services;
        await using (var scope = services.CreateTenantScope(tenantId))
        {
            var account = (await scope.ServiceProvider.GetRequiredService<IFundingAccountRepository>().GetAsync(accountId, Ct))!;
            var amount = new Money(10m, "KES");
            FundingAccountService.ReserveFunds(account, amount);
            scope.ServiceProvider.GetRequiredService<ILedgerEntryRepository>()
                .Add(new LedgerEntryFactory().Record(account, LedgerEntryType.ReservationHold, amount, Guid.NewGuid(), "hold", DateTime.UtcNow));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        // Even the superuser cannot rewrite history.
        await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"UPDATE ledger_entries SET amount = 1 WHERE account_id = '{accountId}'"));
        await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"DELETE FROM ledger_entries WHERE account_id = '{accountId}'"));
        Assert.Equal(1L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM ledger_entries WHERE account_id = '{accountId}'"));
    }

    [Fact]
    public async Task Batch_status_changes_reject_update_and_delete_and_are_hidden_from_other_tenants()
    {
        var (services, tenantId, accountId) = await SeedAccountAsync();
        await using var _ = services;
        var batchId = Guid.NewGuid();
        await using (var scope = services.CreateTenantScope(tenantId))
        {
            var batch = new PayoutBatchFactory().Create(batchId, tenantId, accountId, "KES", "p.csv", "k.csv", "KES", 10, Guid.NewGuid(), DateTime.UtcNow);
            scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>().Add(batch);
            scope.ServiceProvider.GetRequiredService<IPayoutBatchStatusChangeRepository>()
                .Add(new PayoutBatchStatusChangeFactory().Record(batch, fromStatus: null, reason: null, DateTime.UtcNow));
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using (var other = services.CreateTenantScope(Guid.NewGuid()))
        {
            var db = other.ServiceProvider.GetRequiredService<PayRailDbContext>();
            Assert.False(await db.PayoutBatchStatusChanges.IgnoreQueryFilters().AnyAsync(c => c.BatchId == batchId, Ct));
        }

        await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"UPDATE payout_batch_status_changes SET reason = 'x' WHERE batch_id = '{batchId}'"));
        await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"DELETE FROM payout_batch_status_changes WHERE batch_id = '{batchId}'"));
        Assert.Equal(1L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_batch_status_changes WHERE batch_id = '{batchId}'"));
    }

    [Fact]
    public async Task Check_constraint_rejects_negative_balances()
    {
        var (services, _, accountId) = await SeedAccountAsync();
        await using var _ = services;

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            postgres.ScalarAsync<object>($"UPDATE funding_accounts SET available_balance = -1 WHERE id = '{accountId}'"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task Concurrent_update_is_translated_to_concurrency_conflict()
    {
        var (services, tenantId, accountId) = await SeedAccountAsync();
        await using var _ = services;
        await using var first = services.CreateTenantScope(tenantId);
        await using var second = services.CreateTenantScope(tenantId);
        var a1 = (await first.ServiceProvider.GetRequiredService<IFundingAccountRepository>().GetAsync(accountId, Ct))!;
        var a2 = (await second.ServiceProvider.GetRequiredService<IFundingAccountRepository>().GetAsync(accountId, Ct))!;

        FundingAccountService.ReserveFunds(a1, new Money(10m, "KES"));
        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);

        FundingAccountService.ReserveFunds(a2, new Money(20m, "KES"));
        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));
        Assert.Equal(990m, await postgres.ScalarAsync<decimal>($"SELECT available_balance FROM funding_accounts WHERE id = '{accountId}'"));
    }

    [Fact]
    public async Task Duplicate_inbox_row_is_translated_to_duplicate_key()
    {
        await using var services = postgres.BuildServices();
        var messageId = Guid.NewGuid();
        await using (var scope = services.CreateSystemScope())
        {
            scope.ServiceProvider.GetRequiredService<IInbox>().Add(messageId, "TestConsumer", null);
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }

        await using var again = services.CreateSystemScope();
        again.ServiceProvider.GetRequiredService<IInbox>().Add(messageId, "TestConsumer", null);
        var ex = await Assert.ThrowsAsync<DuplicateKeyException>(() => again.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));
        Assert.Equal("pk_inbox_messages", ex.ConstraintName);

        // Same message, different consumer is allowed.
        await using var otherConsumer = services.CreateSystemScope();
        otherConsumer.ServiceProvider.GetRequiredService<IInbox>().Add(messageId, "OtherConsumer", null);
        await otherConsumer.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    }
}
