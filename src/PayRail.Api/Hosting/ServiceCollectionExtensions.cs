using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using PayRail.Api.Identity;
using PayRail.Api.Middleware;
using PayRail.Api.OpenApi;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Infrastructure;
using StackExchange.Redis;

namespace PayRail.Api.Hosting;

/// <summary>
/// Everything that makes this process a web API. Application and Infrastructure register themselves; logging and
/// telemetry come from the shared <c>AddPayRailObservability</c>.
/// </summary>
internal static class ServiceCollectionExtensions
{
    public const string SignInRateLimitPolicy = "sign-in";

    public static IServiceCollection AddPayRailApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment) =>
        services
            .AddPayRailHttp()
            .AddPayRailOpenApi()
            .AddPayRailSignIn(configuration, environment)
            .AddPayRailEdge(configuration)
            .AddPayRailHealthChecks()
            .AddPayRailHttpTelemetry();

    /// <summary>Controllers, clock, RFC 9457 ProblemDetails with correlation id, and enum-as-string JSON.</summary>
    private static IServiceCollection AddPayRailHttp(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Extensions["correlationId"] = CorrelationIdMiddleware.Get(context.HttpContext);
            context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
        });
        services.AddExceptionHandler<ProblemDetailsExceptionHandler>();

        // The web app's server calls the API on the user's behalf and sends their IP in X-Forwarded-For, so the sign-in
        // limit and audit entries see the person, not the web server. Only trusted proxies are believed: loopback by
        // default; add others under ForwardedHeaders (KnownProxies) when the web server runs elsewhere.
        services.Configure<ForwardedHeadersOptions>(options => options.ForwardedHeaders = ForwardedHeaders.XForwardedFor);
        services.AddControllers()
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        return services;
    }

    /// <summary>
    /// Who is calling (§11.6.2): bearer tokens (JWT) for people, API keys for machines, password hashing, the cached
    /// credential lookup, and a per-IP limit on sign-in attempts (on top of the account lockout).
    /// </summary>
    private static IServiceCollection AddPayRailSignIn(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        var settings = new JwtSettings(jwt.Issuer, jwt.Audience, jwt.Lifetime, new SymmetricSecurityKey(SigningKeyBytes(jwt, environment)));
        services.AddSingleton(settings);
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddPayRailIdentity();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = settings.Issuer,
                    ValidAudience = settings.Audience,
                    IssuerSigningKey = settings.SigningKey,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(SignInRateLimitPolicy, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
        return services;
    }

    private static byte[] SigningKeyBytes(JwtOptions jwt, IHostEnvironment environment)
    {
        if (!string.IsNullOrEmpty(jwt.SigningKey))
        {
            var bytes = Encoding.UTF8.GetBytes(jwt.SigningKey);
            return bytes.Length >= 32 ? bytes : throw new InvalidOperationException($"{JwtOptions.SectionName}:SigningKey must be at least 32 bytes.");
        }

        if (environment.IsDevelopment() || environment.IsEnvironment("Testing"))
        {
            // A fresh key per process: fine locally, but tokens stop working when the API restarts.
            return RandomNumberGenerator.GetBytes(32);
        }

        throw new InvalidOperationException($"{JwtOptions.SectionName}:SigningKey is not configured.");
    }

    /// <summary>OpenAPI document with the API-key scheme and the edge headers (rendered by Swagger UI).</summary>
    private static IServiceCollection AddPayRailOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<ApiKeySecurityTransformer>();
            options.AddOperationTransformer<ApiKeySecurityTransformer>();
            options.AddOperationTransformer<EdgeHeadersOperationTransformer>();
        });

    /// <summary>Tenant API keys, Redis, and IdempotentShield scoped per tenant (§7.2, §11.6.1).</summary>
    private static IServiceCollection AddPayRailEdge(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<TenancyOptions>(configuration.GetSection(TenancyOptions.SectionName));
        services.AddSingleton<IConnectionMultiplexer>(_ =>
        {
            var redis = ConfigurationOptions.Parse(configuration.GetConnectionString("Redis") is { Length: > 0 } cs
                ? cs
                : throw new InvalidOperationException("Connection string 'Redis' is not configured."));
            // Keep reconnecting in the background instead of throwing at resolution; guarded endpoints fail closed (503).
            redis.AbortOnConnectFail = false;
            return ConnectionMultiplexer.Connect(redis);
        });
        services.AddIdempotentShield(configuration, options => options.ScopeResolver = http =>
        {
            var tenant = http.RequestServices.GetRequiredService<ITenantContext>();
            return tenant.HasTenant ? tenant.TenantId.ToString("N") : null;
        });
        return services;
    }

    private static IServiceCollection AddPayRailHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"]);
        return services;
    }

    /// <summary>Adds incoming-request spans and metrics on top of the shared telemetry setup.</summary>
    private static IServiceCollection AddPayRailHttpTelemetry(this IServiceCollection services)
    {
        services.AddOpenTelemetry()
            .WithTracing(tracing => tracing.AddAspNetCoreInstrumentation())
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation());
        return services;
    }
}
