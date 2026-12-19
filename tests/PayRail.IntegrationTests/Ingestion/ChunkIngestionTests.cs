using PayRail.Application.Ingestion;
using PayRail.Domain.Enums;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Ingestion;

public sealed class ChunkIngestionTests(PostgresFixture postgres)
{
    // 95 rows, every 10th malformed: 86 valid rows of 10.00 → 860.00 reserved; 9 failed. Chunk size 10 → 10 chunks.
    private static readonly string Csv = IngestionHarness.BuildCsv(95, overrideRow: i => i % 10 == 0 ? $"2547{i:D8},not-a-number,KES,REF-{i}" : null);

    [Fact]
    public async Task Clean_run_ingests_every_row_and_reconciles()
    {
        await using var harness = new IngestionHarness(postgres);
        var (tenantId, accountId, batchId) = await harness.SeedAsync(Csv, balance: 10_000m, chunkSize: 10);

        Assert.Equal(IngestionOutcome.Completed, await harness.IngestAsync(tenantId, batchId));

        var snapshot = await postgres.SnapshotAsync(tenantId, accountId);
        Assert.Equal(new AccountSnapshot(95, 9_140m, 860m, 86, 86, 9), snapshot);
        var batch = await harness.GetBatchAsync(tenantId, batchId);
        Assert.Equal(BatchStatus.Processing, batch.Status);
        Assert.Equal(95, batch.ExpectedItemCount);
        Assert.Equal(860m, batch.TotalAmount);
        Assert.Equal(10L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM bulk_import_chunks WHERE batch_id = '{batchId}'"));
        Assert.Equal("Uploaded>Ingesting,Ingesting>Processing", await postgres.StatusHistoryAsync(batchId));
        Assert.Equal("95 items, 86 reserved, total KES 860.00", await postgres.ScalarAsync<string>($"SELECT reason FROM payout_batch_status_changes WHERE batch_id = '{batchId}' AND to_status = 'Processing'"));
        await postgres.AssertReconcilesAsync(accountId);
    }

    [Fact]
    public async Task Mid_file_crash_then_rerun_from_byte_zero_equals_one_clean_run()
    {
        await using var harness = new IngestionHarness(postgres);
        var clean = await harness.SeedAsync(Csv, balance: 10_000m, chunkSize: 10);
        var crashed = await harness.SeedAsync(Csv, balance: 10_000m, chunkSize: 10);
        await harness.IngestAsync(clean.TenantId, clean.BatchId);

        // Die roughly halfway through the file: some chunks are committed, the rest are not.
        harness.Storage.CrashAfterBytes = System.Text.Encoding.UTF8.GetByteCount(Csv) / 2;
        await Assert.ThrowsAsync<IOException>(() => harness.IngestAsync(crashed.TenantId, crashed.BatchId));
        var partial = await postgres.SnapshotAsync(crashed.TenantId, crashed.AccountId);
        Assert.InRange(partial.Items, 10, 85);
        Assert.Equal(BatchStatus.Ingesting, (await harness.GetBatchAsync(crashed.TenantId, crashed.BatchId)).Status);
        Assert.Equal("Uploaded>Ingesting", await postgres.StatusHistoryAsync(crashed.BatchId));

        harness.Storage.CrashAfterBytes = null;
        Assert.Equal(IngestionOutcome.Completed, await harness.IngestAsync(crashed.TenantId, crashed.BatchId));

        Assert.Equal(
            await postgres.SnapshotAsync(clean.TenantId, clean.AccountId),
            await postgres.SnapshotAsync(crashed.TenantId, crashed.AccountId));
        Assert.Equal("Uploaded>Ingesting,Ingesting>Processing", await postgres.StatusHistoryAsync(crashed.BatchId));
        await postgres.AssertReconcilesAsync(crashed.AccountId);
    }

    [Fact]
    public async Task Rerunning_a_completed_ingestion_changes_nothing()
    {
        await using var harness = new IngestionHarness(postgres);
        var (tenantId, accountId, batchId) = await harness.SeedAsync(Csv, balance: 10_000m, chunkSize: 10);
        await harness.IngestAsync(tenantId, batchId);
        var before = await postgres.SnapshotAsync(tenantId, accountId);

        Assert.Equal(IngestionOutcome.NotIngestable, await harness.IngestAsync(tenantId, batchId));

        Assert.Equal(before, await postgres.SnapshotAsync(tenantId, accountId));
    }

    [Fact]
    public async Task Concurrent_workers_on_the_same_batch_commit_each_chunk_once()
    {
        await using var harness = new IngestionHarness(postgres);
        var clean = await harness.SeedAsync(Csv, balance: 10_000m, chunkSize: 10);
        var raced = await harness.SeedAsync(Csv, balance: 10_000m, chunkSize: 10);
        await harness.IngestAsync(clean.TenantId, clean.BatchId);

        await Task.WhenAll(
            harness.IngestAsync(raced.TenantId, raced.BatchId),
            harness.IngestAsync(raced.TenantId, raced.BatchId),
            harness.IngestAsync(raced.TenantId, raced.BatchId));

        Assert.Equal(
            await postgres.SnapshotAsync(clean.TenantId, clean.AccountId),
            await postgres.SnapshotAsync(raced.TenantId, raced.AccountId));
        // Three racing workers still leave exactly one row per transition.
        Assert.Equal("Uploaded>Ingesting,Ingesting>Processing", await postgres.StatusHistoryAsync(raced.BatchId));
        await postgres.AssertReconcilesAsync(raced.AccountId);
    }

    [Fact]
    public async Task Insufficient_funds_partway_fails_all_remaining_rows_and_keeps_earlier_reservations()
    {
        await using var harness = new IngestionHarness(postgres);
        // 30 + 30 + 30 fit in 100; row 4 (30) does not; row 5 (5) would fit but ingestion has stopped reserving.
        var csv = IngestionHarness.BuildCsv(5, amount: i => i == 5 ? "5" : "30");
        var (tenantId, accountId, batchId) = await harness.SeedAsync(csv, balance: 100m, chunkSize: 2);

        await harness.IngestAsync(tenantId, batchId);

        var snapshot = await postgres.SnapshotAsync(tenantId, accountId);
        Assert.Equal(new AccountSnapshot(5, 10m, 90m, 3, 3, 2), snapshot);
        Assert.Equal(2L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_items WHERE batch_id = '{batchId}' AND failure_code = 'INSUFFICIENT_FUNDS'"));
        Assert.Equal(90m, (await harness.GetBatchAsync(tenantId, batchId)).TotalAmount);
        await postgres.AssertReconcilesAsync(accountId);
    }

    [Fact]
    public async Task Insufficient_funds_decision_survives_a_crash_and_rerun()
    {
        await using var harness = new IngestionHarness(postgres);
        var csv = IngestionHarness.BuildCsv(8, amount: i => i <= 3 ? "30" : "5");
        var (tenantId, accountId, batchId) = await harness.SeedAsync(csv, balance: 70m, chunkSize: 2);

        // Line 3 (30) exceeds the remaining 10 → lines 3..8 fail. Crash after chunk 1 (lines 3-4) was committed.
        var lines = csv.Split('\n');
        harness.Storage.CrashAfterBytes = System.Text.Encoding.UTF8.GetByteCount(string.Join('\n', lines.Take(6)) + "\n") + 3;
        await Assert.ThrowsAsync<IOException>(() => harness.IngestAsync(tenantId, batchId));
        harness.Storage.CrashAfterBytes = null;
        await harness.IngestAsync(tenantId, batchId);

        Assert.Equal(new AccountSnapshot(8, 10m, 60m, 2, 2, 6), await postgres.SnapshotAsync(tenantId, accountId));
        await postgres.AssertReconcilesAsync(accountId);
    }

    [Fact]
    public async Task Duplicate_external_references_fail_later_rows_without_losing_the_chunk()
    {
        await using var harness = new IngestionHarness(postgres);
        var csv = IngestionHarness.BuildCsv(6, reference: i => i is 2 or 5 ? "DUP" : $"REF-{i}");
        var (tenantId, accountId, batchId) = await harness.SeedAsync(csv, balance: 1_000m, chunkSize: 2);

        await harness.IngestAsync(tenantId, batchId);

        Assert.Equal(new AccountSnapshot(6, 950m, 50m, 5, 5, 1), await postgres.SnapshotAsync(tenantId, accountId));
        Assert.Equal("DUPLICATE_EXTERNAL_REFERENCE", await postgres.ScalarAsync<string>($"SELECT failure_code FROM payout_items WHERE batch_id = '{batchId}' AND line_number = 5"));
    }

    [Fact]
    public async Task Empty_file_completes_ingestion_with_zero_items()
    {
        await using var harness = new IngestionHarness(postgres);
        var (tenantId, _, batchId) = await harness.SeedAsync("recipient_identifier,amount,currency\n", balance: 10m, chunkSize: 10);

        await harness.IngestAsync(tenantId, batchId);

        var batch = await harness.GetBatchAsync(tenantId, batchId);
        Assert.Equal(BatchStatus.Processing, batch.Status);
        Assert.Equal(0, batch.ExpectedItemCount);
    }
}
