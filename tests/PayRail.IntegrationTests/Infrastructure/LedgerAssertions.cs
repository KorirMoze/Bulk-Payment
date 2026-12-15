namespace PayRail.IntegrationTests.Infrastructure;

/// <summary>§3.5: sum(holds) − sum(settlements) − sum(compensations) == ReservedBalance, per account.</summary>
public static class LedgerAssertions
{
    public static async Task AssertReconcilesAsync(this PostgresFixture postgres, Guid accountId)
    {
        var ledgerReserved = await postgres.ScalarAsync<decimal>($"""
            SELECT COALESCE(SUM(CASE entry_type
                WHEN 'ReservationHold' THEN amount
                WHEN 'DisbursementSettlement' THEN -amount
                WHEN 'CompensationCredit' THEN -amount END), 0)
            FROM ledger_entries WHERE account_id = '{accountId}'
            """);
        var reserved = await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'");

        Assert.Equal(reserved, ledgerReserved);
    }

    public static async Task<AccountSnapshot> SnapshotAsync(this PostgresFixture postgres, Guid tenantId, Guid accountId) =>
        new(
            await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE tenant_id = '{tenantId}'"),
            await postgres.ScalarAsync<decimal>($"SELECT available_balance FROM funding_accounts WHERE id = '{accountId}'"),
            await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'"),
            await postgres.ScalarAsync<long>($"SELECT count(*) FROM ledger_entries WHERE account_id = '{accountId}'"),
            await postgres.ScalarAsync<long>($"SELECT count(*) FROM outbox_messages WHERE tenant_id = '{tenantId}'"),
            await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE tenant_id = '{tenantId}' AND status = 'Failed'"));
}

public sealed record AccountSnapshot(long Items, decimal Available, decimal Reserved, long LedgerEntries, long OutboxMessages, long FailedItems);
