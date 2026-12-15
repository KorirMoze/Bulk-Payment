using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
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

    [Fact]
    public async Task Docs_are_not_exposed_outside_development_by_default()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", Ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
