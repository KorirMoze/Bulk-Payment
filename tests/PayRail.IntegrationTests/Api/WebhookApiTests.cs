using System.Net;
using System.Text;
using System.Text.Json;
using IdempotentShield.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Common;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;
using PayRail.IntegrationTests.Infrastructure;

namespace PayRail.IntegrationTests.Api;

public sealed class WebhookApiTests(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Guid> SeedProcessingItemAsync(PayRailApiFactory factory)
    {
        var tenantId = PayRailApiFactory.TenantA;
        var accountId = await factory.SeedAccountAsync(tenantId, 1_000m);
        var batch = new PayoutBatchFactory().Create(Guid.NewGuid(), tenantId, accountId, "KES", "w.csv", "none", "KES", 10, Guid.NewGuid(), DateTime.UtcNow);
        var item = new PayoutItemFactory().CreatePending(tenantId, batch.Id, accountId, 1, "254712345104", new Money(10m, "KES"), null, DateTime.UtcNow);
        PayoutItemStateService.MarkProcessing(item, DateTime.UtcNow);
        await using var scope = factory.Services.CreateTenantScope(tenantId);
        scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>().Add(batch);
        scope.ServiceProvider.GetRequiredService<IPayoutItemRepository>().Add(item);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        return item.Id;
    }

    private static HttpRequestMessage Webhook(string provider, object payload, string? secret = PayRailApiFactory.WebhookSecret, DateTimeOffset? at = null)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(payload);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/webhooks/providers/{provider}")
        {
            Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } },
        };
        if (secret is not null)
        {
            request.Headers.Add("X-Signature", WebhookSignature.Create(secret, body, at ?? DateTimeOffset.UtcNow));
        }

        return request;
    }

    [Fact]
    public async Task Verified_webhook_stages_the_outcome_once()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var itemId = await SeedProcessingItemAsync(factory);
        var client = factory.CreateClient();
        var payload = new { eventId = "evt-1", reference = itemId.ToString(), status = "succeeded", providerReference = "MP-123" };

        var first = await client.SendAsync(Webhook("mobile-money", payload), Ct);
        var duplicate = await client.SendAsync(Webhook("mobile-money", payload), Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("Staged", await first.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Contains("Duplicate", await duplicate.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(1L, await postgres.ScalarAsync<long>($"SELECT count(*) FROM outbox_messages WHERE id = '{DeterministicId.ForPayoutSucceeded(itemId)}'", factory.Db));
        Assert.Equal(1L, await postgres.ScalarAsync<long>("SELECT count(*) FROM inbox_messages WHERE consumer_name = 'ProviderWebhook:mobile-money'", factory.Db));
        // The endpoint never touches domain state: the item is still Processing until the consumer runs.
        Assert.Equal("Processing", await postgres.ScalarAsync<string>($"SELECT status FROM payout_items WHERE id = '{itemId}'", factory.Db));
    }

    [Fact]
    public async Task Invalid_stale_or_unknown_provider_signatures_are_rejected()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var itemId = await SeedProcessingItemAsync(factory);
        var client = factory.CreateClient();
        var payload = new { eventId = "evt-2", reference = itemId.ToString(), status = "failed", errorCode = "X" };

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Webhook("mobile-money", payload, secret: null), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Webhook("mobile-money", payload, secret: "wrong"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Webhook("mobile-money", payload, at: DateTimeOffset.UtcNow.AddMinutes(-6)), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Webhook("unknown-rail", payload), Ct)).StatusCode);
        Assert.Equal(0L, await postgres.ScalarAsync<long>("SELECT count(*) FROM outbox_messages", factory.Db));
    }

    [Fact]
    public async Task Webhook_for_unknown_payout_is_404_and_can_be_retried()
    {
        await using var factory = await PayRailApiFactory.CreateAsync(postgres, redis, rabbit);
        var response = await factory.CreateClient().SendAsync(
            Webhook("mobile-money", new { eventId = "evt-3", reference = Guid.NewGuid().ToString(), status = "succeeded" }), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0L, await postgres.ScalarAsync<long>("SELECT count(*) FROM inbox_messages", factory.Db));
    }

    [Fact]
    public void Signature_helper_rejects_tampered_bodies()
    {
        var body = Encoding.UTF8.GetBytes("""{"a":1}""");
        var header = WebhookSignature.Create("s", body, DateTimeOffset.UtcNow);

        Assert.True(WebhookSignature.Verify(header, body, ["s"], DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));
        Assert.False(WebhookSignature.Verify(header, Encoding.UTF8.GetBytes("""{"a":2}"""), ["s"], DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));
        Assert.True(WebhookSignature.Verify(header, body, ["old", "s"], DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5)));
    }
}
