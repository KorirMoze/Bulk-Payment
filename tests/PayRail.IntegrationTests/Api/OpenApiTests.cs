using System.Net;
using System.Text.Json;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Api;

public sealed class OpenApiTests(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Document_describes_api_key_idempotency_and_webhook_signature_and_swagger_ui_is_served()
    {
        await using var baseFactory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        await using var factory = baseFactory.WithWebHostBuilder(b => b.UseSetting("OpenApi:Enabled", "true"));
        using var client = factory.CreateClient();

        using var doc = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json", Ct));
        var root = doc.RootElement;

        var scheme = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("ApiKey");
        Assert.Equal("apiKey", scheme.GetProperty("type").GetString());
        Assert.Equal("X-Api-Key", scheme.GetProperty("name").GetString());

        var create = root.GetProperty("paths").GetProperty("/api/v1/payout-batches").GetProperty("post");
        Assert.Contains(create.GetProperty("parameters").EnumerateArray(),
            p => p.GetProperty("name").GetString() == "Idempotency-Key" && p.GetProperty("required").GetBoolean());
        Assert.True(create.TryGetProperty("security", out _));

        var webhook = root.GetProperty("paths").GetProperty("/api/v1/webhooks/providers/{providerCode}").GetProperty("post");
        Assert.Contains(webhook.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "X-Signature");
        Assert.False(webhook.TryGetProperty("security", out _));

        using var ui = await client.GetAsync("/swagger/index.html", Ct);
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
    }

    /// <summary>
    /// Every operation documents the codes it can return (via <c>PayRailApiConventions</c> or its own attributes), and
    /// every success response has a body schema, so generated clients get typed results.
    /// </summary>
    [Fact]
    public async Task Every_operation_documents_its_status_codes_and_success_body()
    {
        await using var baseFactory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        await using var factory = baseFactory.WithWebHostBuilder(b => b.UseSetting("OpenApi:Enabled", "true"));
        using var client = factory.CreateClient();
        var json = await client.GetStringAsync("/openapi/v1.json", Ct);
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "payrail-openapi.json"), json, Ct);
        using var doc = JsonDocument.Parse(json);

        var actual = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in doc.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject().Where(o => o.Name is "get" or "post"))
            {
                var responses = operation.Value.GetProperty("responses").EnumerateObject().ToList();
                actual[$"{operation.Name.ToUpperInvariant()} {path.Name}"] = string.Join(",", responses.Select(r => r.Name).Order(StringComparer.Ordinal));

                foreach (var success in responses.Where(r => r.Name.StartsWith('2')))
                {
                    Assert.True(
                        success.Value.TryGetProperty("content", out var content) && content.EnumerateObject().Any(c => c.Value.TryGetProperty("schema", out _)),
                        $"{operation.Name} {path.Name} {success.Name} has no body schema");
                }
            }
        }

        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["POST /api/v1/payout-batches"] = "202,400,401,403,404,409,422",
            ["POST /api/v1/payout-batches/upload"] = "202,400,401,403,404,409,422",
            ["GET /api/v1/payout-batches"] = "200,400,401,403",
            ["GET /api/v1/payout-batches/template"] = "200,401",
            ["GET /api/v1/payout-batches/{batchId}"] = "200,401,403,404",
            ["GET /api/v1/payout-batches/{batchId}/status-history"] = "200,401,403,404",
            ["GET /api/v1/payout-batches/{batchId}/items"] = "200,400,401,403,404",
            ["GET /api/v1/payout-batches/{batchId}/ledger-summary"] = "200,401,403,404",
            ["GET /api/v1/payout-batches/{batchId}/items/export"] = "200,400,401,403,404",
            ["GET /api/v1/accounts"] = "200,401,403",
            ["GET /api/v1/accounts/{accountId}"] = "200,401,403,404",
            ["GET /api/v1/ops/summary"] = "200,400,401,403",
            ["POST /api/v1/webhooks/providers/{providerCode}"] = "200,400,401,404",
            ["POST /api/v1/auth/login"] = "200,401,429",
            ["GET /api/v1/me"] = "200,401",
            ["POST /api/v1/me/password"] = "200,400,401",
            ["GET /api/v1/users"] = "200,401,403",
            ["POST /api/v1/users"] = "201,400,401,403,409",
            ["POST /api/v1/users/{userId}/deactivate"] = "200,401,403,404,409,422",
            ["POST /api/v1/users/{userId}/reactivate"] = "200,401,403,404,409,422",
            ["GET /api/v1/api-keys"] = "200,401,403",
            ["POST /api/v1/api-keys"] = "201,400,401,403",
            ["POST /api/v1/api-keys/{apiKeyId}/revoke"] = "200,401,403,404,409,422",
        };
        Assert.Equal(expected.OrderBy(e => e.Key, StringComparer.Ordinal), actual.OrderBy(e => e.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Docs_are_not_exposed_outside_development_by_default()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
