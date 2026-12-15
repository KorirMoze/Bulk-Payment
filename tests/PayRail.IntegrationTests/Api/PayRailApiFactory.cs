using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;
using PayRail.IntegrationTests.Infrastructure;
using PayRail.Worker;

namespace PayRail.IntegrationTests.Api;

/// <summary>
/// The real API host on an isolated database, Redis and a private RabbitMQ topology. Saga consumers are off so
/// tests observe exactly what the edge and ingestion did.
/// </summary>
public sealed class PayRailApiFactory(string db, string redis, string rabbit) : WebApplicationFactory<Program>
{
    public const string TenantAKey = "tenant-a-key";
    public const string TenantBKey = "tenant-b-key";
    public const string WebhookSecret = "whsec_test_secret";

    public static readonly Guid TenantA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid TenantB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    private readonly string _storage = Path.Combine(Path.GetTempPath(), "payrail-tests", Guid.NewGuid().ToString("N"));

    public string Db => db;

    public static async Task<PayRailApiFactory> CreateAsync(PostgresFixture postgres, RedisFixture redis, RabbitMqFixture rabbit) =>
        new(await postgres.CreateIsolatedDatabaseAsync(), redis.ConnectionString, rabbit.ConnectionString);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var prefix = "api" + Guid.NewGuid().ToString("N")[..8];
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:PayRail"] = db,
            ["ConnectionStrings:Redis"] = redis,
            ["Serilog:MinimumLevel:Default"] = "Warning",
            ["Tenancy:ApiKeys:0:KeySha256"] = TenantResolutionMiddleware.Hash(TenantAKey),
            ["Tenancy:ApiKeys:0:TenantId"] = TenantA.ToString(),
            ["Tenancy:ApiKeys:1:KeySha256"] = TenantResolutionMiddleware.Hash(TenantBKey),
            ["Tenancy:ApiKeys:1:TenantId"] = TenantB.ToString(),
            ["IdempotentShield:RedisKeyPrefix"] = prefix,
            ["IdempotentShield:Webhooks:Secrets:mobile-money:0"] = WebhookSecret,
            ["Messaging:RabbitMq:ConnectionString"] = rabbit,
            ["Messaging:RabbitMq:Exchange"] = prefix + ".events",
            ["Messaging:RabbitMq:QueuePrefix"] = prefix,
            ["Messaging:RabbitMq:DeadLetterExchange"] = prefix + ".dlx",
            ["Messaging:RabbitMq:DeadLetterQueue"] = prefix + ".dead-letter",
            ["Messaging:ConsumersEnabled"] = "false",
            ["Outbox:Enabled"] = "false",
            ["Reconciliation:Enabled"] = "false",
            ["Workers:Ingestion:PollInterval"] = "00:00:00.200",
            ["Workers:Finalizer:PollInterval"] = "00:00:00.200",
            ["FileStorage:RootPath"] = _storage,
        };
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.UseEnvironment("Testing");

        // In production the worker is its own process. Here it runs inside the test host, so a test can upload a
        // file and watch the batch get ingested and finalized. Saga consumers stay off (see settings above).
        builder.ConfigureServices((context, services) => services.AddPayRailWorker(context.Configuration));
    }

    public HttpClient ClientFor(string apiKey)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    public async Task<Guid> SeedAccountAsync(Guid tenantId, decimal balance, string currency = "KES")
    {
        var accountId = Guid.NewGuid();
        await using var scope = Services.CreateTenantScope(tenantId);
        scope.ServiceProvider.GetRequiredService<IFundingAccountRepository>().Add(new FundingAccountFactory().Open(accountId, tenantId, new Money(balance, currency)));
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return accountId;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_storage))
        {
            Directory.Delete(_storage, recursive: true);
        }
    }
}
