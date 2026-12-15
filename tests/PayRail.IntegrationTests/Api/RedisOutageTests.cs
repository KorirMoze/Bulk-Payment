using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Api;

/// <summary>
/// Redis backs only the idempotency guard. When it is down (or rejects auth), docs, health checks and reads keep
/// working, and guarded money endpoints fail closed with 503 instead of crashing every request with 500.
/// </summary>
public sealed class RedisOutageTests(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unreachable_redis_only_affects_idempotent_endpoints()
    {
        await using var baseFactory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        await using var factory = baseFactory.WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Redis", "127.0.0.1:1,connectTimeout=500,syncTimeout=500")
            .UseSetting("OpenApi:Enabled", "true"));
        var accountId = await baseFactory.SeedAccountAsync(PayRailApiFactory.TenantA, 100m);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", PayRailApiFactory.TenantAKey);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/swagger/index.html", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/accounts/{accountId}", Ct)).StatusCode);

        using var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payout-batches")
        {
            Content = JsonContent.Create(new
            {
                sourceAccountId = accountId,
                currency = "KES",
                items = new[] { new { recipientIdentifier = "254700000001", amount = 10m } },
            }),
        };
        create.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var response = await client.SendAsync(create, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0L, await postgres.ScalarAsync<long>("SELECT count(*) FROM payout_batches", baseFactory.Db));
    }
}
