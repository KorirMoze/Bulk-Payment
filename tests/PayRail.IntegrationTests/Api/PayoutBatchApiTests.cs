using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PayRail.Api.Contracts.PayoutBatches;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Api;

public sealed class PayoutBatchApiTests(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object BatchBody(Guid accountId, int items = 5, decimal amount = 100m, string currency = "KES") => new
    {
        sourceAccountId = accountId,
        currency,
        fileName = "payroll.csv",
        chunkSize = 2,
        items = Enumerable.Range(1, items).Select(i => new { recipientIdentifier = $"2547{i:D8}", amount, externalReference = $"INV-{i}" }).ToArray(),
    };

    private static HttpRequestMessage Post(object body, string? idempotencyKey, Guid? correlationId = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches") { Content = JsonContent.Create(body) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (correlationId is { } c)
        {
            request.Headers.Add("X-Correlation-Id", c.ToString());
        }

        return request;
    }

    private static async Task WaitForStatusAsync(HttpClient client, Guid batchId, string status)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var batch = await client.GetFromJsonAsync<JsonElement>($"/api/v1/payout-batches/{batchId}", Ct);
            if (batch.GetProperty("status").GetString() == status)
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Batch {batchId} did not reach {status}; last: {batch.GetProperty("status")}");
            await Task.Delay(200, Ct);
        }
    }

    [Fact]
    public async Task Ten_concurrent_posts_with_one_idempotency_key_create_one_batch_and_reserve_once()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var body = BatchBody(accountId, items: 5, amount: 100m);
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.SendAsync(Post(body, key), Ct)));

        var accepted = responses.Where(r => r.StatusCode == HttpStatusCode.Accepted).ToList();
        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.Conflict }));
        Assert.NotEmpty(accepted);
        var bodies = await Task.WhenAll(accepted.Select(r => r.Content.ReadAsStringAsync(Ct)));
        Assert.Single(bodies.Distinct());
        Assert.Equal(1L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM payout_batches WHERE tenant_id = '{PayRailApiFactory.TenantA}'", factory.Db));

        var batchId = JsonSerializer.Deserialize<JsonElement>(bodies[0]).GetProperty("batchId").GetGuid();
        await WaitForStatusAsync(client, batchId, "Processing");
        Assert.Equal(500m, await postgres.ScalarAsync<decimal>($"SELECT reserved_balance FROM funding_accounts WHERE id = '{accountId}'", factory.Db));
        Assert.Equal(5L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM ledger_entries WHERE account_id = '{accountId}' AND entry_type = 'ReservationHold'", factory.Db));
        // Ten racing creates leave one creation row: the losers' rows rolled back with their batch insert.
        Assert.StartsWith("->Uploaded,Uploaded>Ingesting,Ingesting>Processing", await postgres.StatusHistoryAsync(batchId, factory.Db));

        // A later retry replays the original 202 verbatim.
        var replay = await client.SendAsync(Post(body, key), Ct);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Equal(bodies[0], await replay.Content.ReadAsStringAsync(Ct));
        Assert.True(replay.Headers.Contains("Idempotent-Replayed"));
    }

    [Fact]
    public async Task Status_history_returns_the_batch_timeline_oldest_first()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var created = await (await client.SendAsync(Post(BatchBody(accountId), Guid.NewGuid().ToString()), Ct)).Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct);
        await WaitForStatusAsync(client, created!.BatchId, "Processing");

        var history = await client.GetFromJsonAsync<List<PayoutBatchStatusChangeResponse>>($"/api/v1/payout-batches/{created.BatchId}/status-history", Json, Ct);

        // Payouts may already be finalizing, so check the first three rows only.
        Assert.NotNull(history);
        Assert.True(history.Count >= 3);
        Assert.Equal((null, "Uploaded"), (history[0].FromStatus, history[0].ToStatus));
        Assert.Equal(("Uploaded", "Ingesting"), (history[1].FromStatus, history[1].ToStatus));
        Assert.Equal(("Ingesting", "Processing"), (history[2].FromStatus, history[2].ToStatus));
        Assert.Equal("5 items, 5 reserved, total KES 500.00", history[2].Reason);
        Assert.True(history.Zip(history.Skip(1)).All(p => p.First.OccurredOnUtc <= p.Second.OccurredOnUtc));
    }

    [Fact]
    public async Task Reusing_a_key_with_a_different_payload_is_rejected()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 10_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var key = Guid.NewGuid().ToString();

        Assert.Equal(HttpStatusCode.Accepted, (await client.SendAsync(Post(BatchBody(accountId, amount: 10m), key), Ct)).StatusCode);
        var second = await client.SendAsync(Post(BatchBody(accountId, amount: 20m), key), Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Same_key_from_different_tenants_does_not_collide()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var a = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var b = await factory.SeedAccountAsync(PayRailApiFactory.TenantB, 1_000m);
        var key = "shared-key-123";

        var ra = await factory.ClientFor(PayRailApiFactory.TenantAKey).SendAsync(Post(BatchBody(a), key), Ct);
        var rb = await factory.ClientFor(PayRailApiFactory.TenantBKey).SendAsync(Post(BatchBody(b), key), Ct);

        Assert.Equal(HttpStatusCode.Accepted, ra.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, rb.StatusCode);
        Assert.NotEqual(
            (await ra.Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct))!.BatchId,
            (await rb.Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct))!.BatchId);
    }

    [Fact]
    public async Task Edge_errors_map_to_problem_details()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);

        // No API key → 401.
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().SendAsync(Post(BatchBody(accountId), "k1"), Ct)).StatusCode);
        // No idempotency key → 400.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Post(BatchBody(accountId), null), Ct)).StatusCode);
        // Validation → 400 with field errors.
        var invalid = await client.SendAsync(Post(new { sourceAccountId = accountId, currency = "XYZ", items = new[] { new { recipientIdentifier = "2547", amount = 1m } } }, "k2"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("currency", await invalid.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        // Unknown account → 404.
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(Post(BatchBody(Guid.NewGuid()), "k3"), Ct)).StatusCode);
        // Batch currency differs from account currency → 422 (DomainException).
        var mismatch = await client.SendAsync(Post(BatchBody(accountId, currency: "UGX"), "k4"), Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mismatch.StatusCode);
        var problem = await mismatch.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(problem.TryGetProperty("correlationId", out _));
    }

    [Fact]
    public async Task Tenant_cannot_see_or_use_another_tenants_resources_and_gets_404()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountA = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var clientA = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var clientB = factory.ClientFor(PayRailApiFactory.TenantBKey);
        var created = await (await clientA.SendAsync(Post(BatchBody(accountA), Guid.NewGuid().ToString()), Ct)).Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct);

        Assert.Equal(HttpStatusCode.OK, (await clientA.GetAsync($"/api/v1/payout-batches/{created!.BatchId}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/payout-batches/{created.BatchId}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/payout-batches/{created.BatchId}/items", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/payout-batches/{created.BatchId}/status-history", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/v1/accounts/{accountA}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.SendAsync(Post(BatchBody(accountA), Guid.NewGuid().ToString()), Ct)).StatusCode);
    }

    [Fact]
    public async Task Malformed_json_body_is_a_400_problem_with_correlation_id_and_creates_nothing()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches")
        {
            Content = new StringContent("{\"sourceAccountId\": \"not-a-guid\", \"items\": [", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(problem.TryGetProperty("correlationId", out _));
        Assert.Equal(0L, await postgres.ScalarAsync<long>("SELECT count(*) FROM payout_batches", factory.Db));
    }

    [Fact]
    public async Task Responses_use_contract_dtos_and_unknown_status_filter_is_a_400()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var created = await (await client.SendAsync(Post(BatchBody(accountId), Guid.NewGuid().ToString()), Ct)).Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct);

        var batch = await client.GetFromJsonAsync<PayoutBatchResponse>($"/api/v1/payout-batches/{created!.BatchId}", Json, Ct);
        Assert.Equal(created.BatchId, batch!.Id);
        Assert.False(string.IsNullOrEmpty(batch.Status));

        var page = await client.GetFromJsonAsync<PayoutItemPageResponse>($"/api/v1/payout-batches/{created.BatchId}/items?status=pending", Json, Ct);
        Assert.NotNull(page);

        var invalid = await client.GetAsync($"/api/v1/payout-batches/{created.BatchId}/items?status=Bogus", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.True(problem.GetProperty("errors").TryGetProperty("status", out _));
    }

    [Fact]
    public async Task Upload_streams_a_csv_file_into_a_batch_and_propagates_correlation_id()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var correlationId = Guid.NewGuid();
        var csv = "recipient_identifier,amount,currency,external_reference\n254700000001,10.005,KES,A\n254700000002,abc,KES,B\n254700000003,20,KES,C\n";

        using var form = new MultipartFormDataContent
        {
            { new StringContent(accountId.ToString()), "sourceAccountId" },
            { new StringContent("KES"), "currency" },
        };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", "payroll.csv");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches/upload") { Content = form };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        request.Headers.Add("X-Correlation-Id", correlationId.ToString());

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(correlationId.ToString(), response.Headers.GetValues("X-Correlation-Id").Single());
        var batchId = (await response.Content.ReadFromJsonAsync<PayoutBatchAcceptedResponse>(Json, Ct))!.BatchId;
        await WaitForStatusAsync(client, batchId, "Processing");

        var batch = await client.GetFromJsonAsync<JsonElement>($"/api/v1/payout-batches/{batchId}", Ct);
        Assert.Equal(3, batch.GetProperty("expectedItemCount").GetInt32());
        Assert.Equal(30.01m, batch.GetProperty("totalAmount").GetDecimal());
        var items = await client.GetFromJsonAsync<JsonElement>($"/api/v1/payout-batches/{batchId}/items?status=Failed", Ct);
        var failed = Assert.Single(items.GetProperty("items").EnumerateArray());
        Assert.Equal("INVALID_ROW", failed.GetProperty("failureCode").GetString());
        Assert.Equal("2547****0002", failed.GetProperty("recipientIdentifier").GetString());
        Assert.Equal(correlationId, await postgres.ScalarAsync<Guid>($"SELECT correlation_id FROM payout_batches WHERE id = '{batchId}'", factory.Db));
        Assert.Contains(correlationId.ToString(), await postgres.ScalarAsync<string>($"SELECT payload::text FROM outbox_messages LIMIT 1", factory.Db), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retried_upload_with_a_new_multipart_boundary_is_replayed_not_rejected()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        var client = factory.ClientFor(PayRailApiFactory.TenantAKey);
        var key = Guid.NewGuid().ToString();
        var csv = Encoding.UTF8.GetBytes("recipient_identifier,amount,currency\n254700000001,10,KES\n");

        HttpRequestMessage Upload(byte[] content)
        {
            var form = new MultipartFormDataContent("boundary-" + Guid.NewGuid().ToString("N"))
            {
                { new StringContent(accountId.ToString()), "sourceAccountId" },
                { new StringContent("KES"), "currency" },
                { new ByteArrayContent(content), "file", "p.csv" },
            };
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches/upload") { Content = form };
            request.Headers.Add("Idempotency-Key", key);
            return request;
        }

        var first = await client.SendAsync(Upload(csv), Ct);
        var retry = await client.SendAsync(Upload(csv), Ct);
        var changed = await client.SendAsync(Upload(Encoding.UTF8.GetBytes("recipient_identifier,amount,currency\n254700000001,99,KES\n")), Ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.True(retry.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await retry.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, changed.StatusCode);
    }

    [Fact]
    public async Task Upload_with_unreadable_header_is_rejected_with_400()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var accountId = await factory.SeedAccountAsync(PayRailApiFactory.TenantA, 1_000m);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(accountId.ToString()), "sourceAccountId" },
            { new StringContent("KES"), "currency" },
            { new ByteArrayContent(Encoding.UTF8.GetBytes("phone,value\n1,2\n")), "file", "bad.csv" },
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches/upload") { Content = form };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await factory.ClientFor(PayRailApiFactory.TenantAKey).SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0L, await postgres.ScalarAsync<long>("SELECT count(*) FROM payout_batches", factory.Db));
    }
}
