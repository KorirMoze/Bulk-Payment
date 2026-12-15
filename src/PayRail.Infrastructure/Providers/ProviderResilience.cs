using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Polly.Timeout;

namespace PayRail.Infrastructure.Providers;

/// <summary>
/// Resilience for provider HTTP clients (§7.3): total timeout, then exponential backoff with jitter, a circuit
/// breaker, and a per-attempt timeout. Only 408, 429, 500, 502, 503, 504, connection errors and attempt timeouts
/// count as transient. A POST is retried only if it carries the provider idempotency key.
/// </summary>
public static class ProviderResilience
{
    private static readonly HashSet<HttpStatusCode> TransientStatusCodes =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout,
    ];

    public static IHttpClientBuilder AddProviderClient<TAdapter>(this IServiceCollection services, string name, HttpProviderOptions options)
        where TAdapter : class
    {
        var builder = services.AddHttpClient<TAdapter>(name, client =>
        {
            client.BaseAddress = options.BaseUrl ?? throw new InvalidOperationException($"Providers:{name}:BaseUrl is not configured.");
            client.Timeout = Timeout.InfiniteTimeSpan; // the pipeline owns timeouts
            if (!string.IsNullOrEmpty(options.ApiToken))
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiToken);
            }
        });

        builder.AddResilienceHandler($"{name}-pipeline", pipeline =>
        {
            pipeline.AddTimeout(options.TotalTimeout);
            pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = options.MaxRetryAttempts,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = options.RetryBaseDelay,
                ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome) && IsSafeToRetry(args.Context)),
            });
            pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = options.CircuitFailureRatio,
                MinimumThroughput = options.CircuitMinimumThroughput,
                SamplingDuration = TimeSpan.FromSeconds(30),
                BreakDuration = options.CircuitBreakDuration,
                ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome)),
            });
            pipeline.AddTimeout(options.AttemptTimeout);
        });

        return builder;
    }

    internal static bool IsTransient(Outcome<HttpResponseMessage> outcome) => outcome switch
    {
        { Exception: HttpRequestException or TimeoutRejectedException } => true,
        { Result: { } response } => TransientStatusCodes.Contains(response.StatusCode),
        _ => false,
    };

    /// <summary>GETs are always safe; a POST only when it carries the provider idempotency key (§4.2).</summary>
    internal static bool IsSafeToRetry(ResilienceContext context)
    {
        var request = context.GetRequestMessage();
        return request is null
            || request.Method == HttpMethod.Get
            || request.Headers.Contains(HttpPayoutProviderAdapter.IdempotencyKeyHeader);
    }
}
