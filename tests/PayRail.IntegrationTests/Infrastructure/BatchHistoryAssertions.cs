namespace PayRail.IntegrationTests.Infrastructure;

/// <summary>Reads a batch's status timeline as <c>"From>To,From>To"</c> (creation row: <c>"-&gt;Uploaded"</c>).</summary>
public static class BatchHistoryAssertions
{
    public static Task<string?> StatusHistoryAsync(this PostgresFixture postgres, Guid batchId, string? appConnectionString = null) =>
        postgres.ScalarAsync<string?>(
            $"""
            SELECT string_agg(COALESCE(from_status, '-') || '>' || to_status, ',' ORDER BY occurred_on_utc, id)
            FROM payout_batch_status_changes WHERE batch_id = '{batchId}'
            """,
            appConnectionString);
}
