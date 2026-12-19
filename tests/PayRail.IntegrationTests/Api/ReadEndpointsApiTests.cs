using System.Net;
using System.Text.Json;
using PayRail.Api.Contracts.Accounts;
using PayRail.Api.Contracts.Ops;
using PayRail.Api.Contracts.PayoutBatches;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Api;

/// <summary>
/// The read endpoints behind the web screens: batch list, batch progress, ledger summary, item export, template,
/// accounts and the ops summary. Saga consumers are off in this host, so valid items stay Pending after ingestion.
/// </summary>
public sealed class ReadEndpointsApiTests(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Four valid rows of 100 and, on line 3, an invalid recipient whose reference looks like a formula.</summary>
    private static object BatchBody(Guid accountId, string fileName) => new
    {
        sourceAccountId = accountId,
        currency = "KES",
        fileName,
        chunkSize = 2,
        items = new object[]
        {
            new { recipientIdentifier = "254700000001", amount = 100m, externalReference = "INV-1" },
            new { recipientIdentifier = "254700000002", amount = 100m, externalReference = "INV-2" },
            new { recipientIdentifier = "bad!", amount = 100m, externalReference = "=HYPERLINK(\"x\")" },
            new { recipientIdentifier = "254700000004", amount = 100m, externalReference = "INV-4" },
            new { recipientIdentifier = "254700000005", amount = 100m, externalReference = "INV-5" },
        },
    };

    private static async Task<Guid> CreateBatchAsync(HttpClient client, Guid accountId, string fileName = "payroll.csv")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches") { Content = JsonContent.Create(BatchBody(accountId, fileName)) };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct))!.BatchId;
    }

    private static async Task<PayoutBatchResponse> WaitForProcessingAsync(HttpClient client, Guid batchId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var batch = (await client.GetFromJsonAsync<PayoutBatchResponse>($"/api/v1/payout-batches/{batchId}", Json, Ct))!;
            if (batch.Status == "Processing")
            {
                return batch;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Batch {batchId} did not reach Processing; last: {batch.Status}");
            await Task.Delay(200, Ct);
        }
    }

    [Fact]
    public async Task Batch_shows_amounts_by_status_and_ingestion_progress()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);

        var batch = await WaitForProcessingAsync(client, await CreateBatchAsync(client, accountId));

        Assert.Equal(3, batch.ChunksImported); // 5 rows in chunks of 2
        Assert.Equal(5, batch.RowsImported);
        Assert.Equal(4, batch.ItemCounts["Pending"]);
        Assert.Equal(1, batch.ItemCounts["Failed"]);
        Assert.Equal(400m, batch.AmountsByStatus["Pending"]);
        Assert.Equal(0m, batch.AmountsByStatus["Failed"]); // invalid rows are stored with amount 0
    }

    [Fact]
    public async Task Batch_list_is_newest_first_paged_with_a_page_token_and_scoped_to_the_tenant()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var ids = new List<Guid>();
        foreach (var name in new[] { "first.csv", "second.csv", "third.csv" })
        {
            ids.Add(await CreateBatchAsync(client, accountId, name));
            await WaitForProcessingAsync(client, ids[^1]);
        }

        var page1 = await client.GetFromJsonAsync<PayoutBatchPageResponse>("/api/v1/payout-batches?take=2", Json, Ct);
        var page2 = await client.GetFromJsonAsync<PayoutBatchPageResponse>($"/api/v1/payout-batches?take=2&pageToken={page1!.NextPageToken}", Json, Ct);

        Assert.Equal(["third.csv", "second.csv"], page1.Items.Select(b => b.FileName));
        Assert.NotNull(page1.NextPageToken);
        Assert.Equal(["first.csv"], page2!.Items.Select(b => b.FileName));
        Assert.Null(page2.NextPageToken);
        var first = page2.Items[0];
        Assert.Equal((4, 1, 3, 5), (first.ItemCounts["Pending"], first.ItemCounts["Failed"], first.ChunksImported, first.RowsImported));

        var filtered = await client.GetFromJsonAsync<PayoutBatchPageResponse>($"/api/v1/payout-batches?sourceAccountId={accountId}&status=processing", Json, Ct);
        Assert.Equal(3, filtered!.Items.Count);
        var otherTenant = await factory.ClientFor(PayRailApiFactory.TenantBKey).GetFromJsonAsync<PayoutBatchPageResponse>("/api/v1/payout-batches", Json, Ct);
        Assert.Empty(otherTenant!.Items);
    }

    [Theory]
    [InlineData("?pageToken=not-a-page-token")]
    [InlineData("?take=0")]
    [InlineData("?take=101")]
    [InlineData("?status=Shipped")]
    [InlineData("?status=3")]
    public async Task Batch_list_rejects_bad_query_values(string query)
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);

        var response = await factory.ClientFor(PayRailApiFactory.TenantAKey).GetAsync($"/api/v1/payout-batches{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ledger_summary_matches_the_payouts_in_flight_and_hides_other_tenants_batches()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var batchId = await CreateBatchAsync(client, accountId);
        await WaitForProcessingAsync(client, batchId);

        var summary = await client.GetFromJsonAsync<PayoutBatchLedgerSummaryResponse>($"/api/v1/payout-batches/{batchId}/ledger-summary", Json, Ct);

        Assert.Equal((4, 400m), (summary!.HoldCount, summary.HoldAmount)); // the invalid row reserves nothing
        Assert.Equal((0, 0), (summary.SettlementCount, summary.CompensationCount));
        Assert.Equal(400m, summary.ReservedAmount);
        Assert.Equal(400m, summary.InFlightAmount);
        Assert.True(summary.Balanced);

        var crossTenant = await factory.ClientFor(PayRailApiFactory.TenantBKey).GetAsync($"/api/v1/payout-batches/{batchId}/ledger-summary", Ct);
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
    }

    [Fact]
    public async Task Failed_rows_export_is_masked_csv_that_spreadsheets_will_not_run_as_formulas()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var batchId = await CreateBatchAsync(client, accountId);
        await WaitForProcessingAsync(client, batchId);

        var response = await client.GetAsync($"/api/v1/payout-batches/{batchId}/items/export?status=Failed", Ct);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"batch-{batchId:N}-failed.csv", response.Content.Headers.ContentDisposition?.ToString(), StringComparison.Ordinal);
        Assert.Equal("line_number,recipient_identifier,amount,currency,external_reference,status,failure_code,failure_reason,provider_reference", lines[0]);
        var row = Assert.Single(lines[1..]);
        Assert.StartsWith("3,****,0,KES,\"'=HYPERLINK(\"\"x\"\")\",Failed,INVALID_ROW,", row, StringComparison.Ordinal);

        var all = await client.GetStringAsync($"/api/v1/payout-batches/{batchId}/items/export", Ct);
        Assert.Contains("1,2547****0001,100,KES,INV-1,Pending,", all, StringComparison.Ordinal);
        Assert.DoesNotContain("254700000001", all, StringComparison.Ordinal);

        var crossTenant = await factory.ClientFor(PayRailApiFactory.TenantBKey).GetAsync($"/api/v1/payout-batches/{batchId}/items/export", Ct);
        Assert.Equal(HttpStatusCode.NotFound, crossTenant.StatusCode);
        Assert.Equal("application/problem+json", crossTenant.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Template_is_the_canonical_header_with_an_example_row()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);

        var response = await factory.ClientFor(PayRailApiFactory.TenantAKey).GetAsync("/api/v1/payout-batches/template", Ct);
        var lines = (await response.Content.ReadAsStringAsync(Ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("recipient_identifier,amount,currency,external_reference,recipient_name", lines[0]);
        Assert.Equal(2, lines.Length);
    }

    [Fact]
    public async Task Accounts_list_only_the_callers_accounts()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var kes = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var ugx = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 50_000m, "UGX");
        await factory.SeedAccountAsync(PayRailApiFactory.TenantB, 1_000m);

        var accounts = await factory.ClientFor(PayRailApiFactory.TenantAKey).GetFromJsonAsync<List<FundingAccountResponse>>("/api/v1/accounts", Json, Ct);

        Assert.Equal([(kes, "KES", 1_000m), (ugx, "UGX", 50_000m)], accounts!.Select(a => (a.Id, a.Currency, a.AvailableBalance)));
    }

    [Fact]
    public async Task Ops_summary_reports_failures_and_balances_per_currency_for_the_period()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        await factory.SeedAccountAsync(PayRailApiFactory.TenantB, 99_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        await WaitForProcessingAsync(client, await CreateBatchAsync(client, accountId));
        var from = DateTime.UtcNow.AddHours(-1).ToString("O");
        var to = DateTime.UtcNow.AddHours(1).ToString("O");

        var summary = await client.GetFromJsonAsync<OpsSummaryResponse>($"/api/v1/ops/summary?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}", Json, Ct);

        var kes = Assert.Single(summary!.Currencies);
        Assert.Equal("KES", kes.Currency);
        Assert.Equal((0, 0m, 0, 0m), (kes.PaidOutCount, kes.PaidOutAmount, kes.ReleasedCount, kes.ReleasedAmount));
        Assert.Equal(1, kes.FailedCount);
        Assert.Equal(0, kes.ProcessingCount);
        Assert.Equal((9_600m, 400m), (kes.AvailableBalance, kes.ReservedBalance));

        var earlier = await client.GetFromJsonAsync<OpsSummaryResponse>("/api/v1/ops/summary?from=2020-01-01T00:00:00Z&to=2020-02-01T00:00:00Z", Json, Ct);
        Assert.Equal(0, Assert.Single(earlier!.Currencies).FailedCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?from=2026-12-01T00:00:00Z")]
    [InlineData("?from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z")]
    [InlineData("?from=2025-01-01T00:00:00Z&to=2026-12-01T00:00:00Z")]
    public async Task Ops_summary_rejects_a_missing_backwards_or_too_long_period(string query)
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);

        var response = await factory.ClientFor(PayRailApiFactory.TenantAKey).GetAsync($"/api/v1/ops/summary{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
