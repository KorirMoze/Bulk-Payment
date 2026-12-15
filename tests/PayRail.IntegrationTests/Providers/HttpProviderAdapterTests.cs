using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Providers;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Providers;

namespace PayRail.IntegrationTests.Providers;

/// <summary>Classification and resilience of the HTTP adapters against a scripted provider (no containers).</summary>
public sealed class HttpProviderAdapterTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class ScriptedHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Calls;

        public List<string?> IdempotencyKeys { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref Calls);
            IdempotencyKeys.Add(request.Headers.TryGetValues(HttpPayoutProviderAdapter.IdempotencyKeyHeader, out var v) ? v.Single() : null);
            return respond(request, call);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static (MobileMoneyAdapter Adapter, ServiceProvider Services) Build(ScriptedHandler handler, TimeSpan? attemptTimeout = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddProviderClient<MobileMoneyAdapter>(MobileMoneyAdapter.Code, new HttpProviderOptions
        {
            BaseUrl = new Uri("https://provider.test/v1/"),
            ApiToken = "secret",
            MaxRetryAttempts = 3,
            RetryBaseDelay = TimeSpan.FromMilliseconds(1),
            AttemptTimeout = attemptTimeout ?? TimeSpan.FromSeconds(5),
            TotalTimeout = TimeSpan.FromSeconds(10),
            CircuitMinimumThroughput = 100,
        }).ConfigurePrimaryHttpMessageHandler(() => handler);
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<MobileMoneyAdapter>(), provider);
    }

    private static DisbursementRequest Request() => new(Guid.NewGuid(), Guid.NewGuid(), "254712345104", new Money(100m, "KES"), "INV-1");

    [Theory]
    [InlineData("""{"status":"settled","providerReference":"MP-1"}""", DisbursementOutcome.Settled)]
    [InlineData("""{"status":"accepted","providerReference":"MP-2"}""", DisbursementOutcome.Accepted)]
    [InlineData("""{"status":"rejected","errorCode":"INVALID_RECIPIENT","errorMessage":"bad msisdn"}""", DisbursementOutcome.TerminalRejection)]
    [InlineData("""{"status":"weird"}""", DisbursementOutcome.Unknown)]
    public async Task Classifies_success_responses(string body, DisbursementOutcome expected)
    {
        var handler = new ScriptedHandler((_, _) => Task.FromResult(Json(HttpStatusCode.OK, body)));
        var (adapter, services) = Build(handler);
        await using var _ = services;

        var result = await adapter.DisburseAsync(Request(), Ct);

        Assert.Equal(expected, result.Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, DisbursementOutcome.TerminalRejection, 1)]
    [InlineData(HttpStatusCode.UnprocessableEntity, DisbursementOutcome.TerminalRejection, 1)]
    [InlineData(HttpStatusCode.Unauthorized, DisbursementOutcome.Unknown, 1)]
    [InlineData(HttpStatusCode.Conflict, DisbursementOutcome.Unknown, 1)]
    [InlineData(HttpStatusCode.ServiceUnavailable, DisbursementOutcome.Unknown, 4)]
    [InlineData(HttpStatusCode.GatewayTimeout, DisbursementOutcome.Unknown, 4)]
    [InlineData(HttpStatusCode.TooManyRequests, DisbursementOutcome.Unknown, 4)]
    public async Task Classifies_error_statuses_and_retries_only_transient_ones(HttpStatusCode status, DisbursementOutcome expected, int expectedCalls)
    {
        var handler = new ScriptedHandler((_, _) => Task.FromResult(Json(status, """{"errorCode":"E","errorMessage":"m"}""")));
        var (adapter, services) = Build(handler);
        await using var _ = services;

        var result = await adapter.DisburseAsync(Request(), Ct);

        Assert.Equal(expected, result.Outcome);
        Assert.Equal(expectedCalls, handler.Calls);
    }

    [Fact]
    public async Task Retries_reuse_the_same_idempotency_key_and_can_recover()
    {
        var handler = new ScriptedHandler((_, call) => Task.FromResult(call < 3
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : Json(HttpStatusCode.OK, """{"status":"settled","providerReference":"MP-9"}""")));
        var (adapter, services) = Build(handler);
        await using var _ = services;
        var request = Request();

        var result = await adapter.DisburseAsync(request, Ct);

        Assert.Equal(DisbursementOutcome.Settled, result.Outcome);
        Assert.Equal(3, handler.Calls);
        Assert.All(handler.IdempotencyKeys, k => Assert.Equal(request.PayoutItemId.ToString("D"), k));
    }

    [Fact]
    public async Task Connection_failures_and_timeouts_are_unknown_never_rejections()
    {
        var reset = new ScriptedHandler((_, _) => throw new HttpRequestException("connection reset"));
        var (adapter, services) = Build(reset);
        await using (services)
        {
            Assert.Equal(DisbursementOutcome.Unknown, (await adapter.DisburseAsync(Request(), Ct)).Outcome);
            Assert.Equal(4, reset.Calls);
        }

        var slow = new ScriptedHandler(async (_, _) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), Ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var (slowAdapter, slowServices) = Build(slow, attemptTimeout: TimeSpan.FromMilliseconds(50));
        await using (slowServices)
        {
            Assert.Equal(DisbursementOutcome.Unknown, (await slowAdapter.DisburseAsync(Request(), Ct)).Outcome);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"status":"succeeded","providerReference":"MP-1"}""", ProviderPayoutState.Succeeded)]
    [InlineData(HttpStatusCode.OK, """{"status":"failed","errorCode":"X"}""", ProviderPayoutState.Failed)]
    [InlineData(HttpStatusCode.OK, """{"status":"pending"}""", ProviderPayoutState.Pending)]
    [InlineData(HttpStatusCode.NotFound, "{}", ProviderPayoutState.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, "{}", ProviderPayoutState.Unknown)]
    public async Task Maps_status_queries(HttpStatusCode status, string body, ProviderPayoutState expected)
    {
        var handler = new ScriptedHandler((_, _) => Task.FromResult(Json(status, body)));
        var (adapter, services) = Build(handler);
        await using var _ = services;

        Assert.Equal(expected, (await adapter.GetStatusAsync(Guid.NewGuid(), Ct)).State);
    }
}
