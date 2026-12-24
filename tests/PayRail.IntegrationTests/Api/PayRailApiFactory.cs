using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using PayRail.Api.Contracts.Identity;
using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Enums;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Identity;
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
    public const string UserPassword = "correct horse battery staple";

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

    /// <summary>Adds a person who can sign in with <see cref="UserPassword"/>. Returns the user id.</summary>
    public async Task<Guid> SeedUserAsync(Guid tenantId, string email, params UserRole[] roles)
    {
        await using var scope = Services.CreateTenantScope(tenantId);
        var user = new UserFactory().CreatePerson(tenantId, email, email.Split('@')[0], roles, new Pbkdf2PasswordHasher().Hash(UserPassword), DateTime.UtcNow);
        scope.ServiceProvider.GetRequiredService<IUserRepository>().Add(user);
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(TestContext.Current.CancellationToken);
        return user.Id;
    }

    /// <summary>Signs in and returns a client that sends the bearer token.</summary>
    public async Task<HttpClient> SignedInClientAsync(string email, string password = UserPassword)
    {
        var client = CreateClient();
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        var signedIn = await response.Content.ReadFromJsonAsync<SignInResponse>(TestContext.Current.CancellationToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signedIn!.AccessToken);
        return client;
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
