using System.Text.Json.Serialization;
using IdempotentShield.AspNetCore;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PayRail.Api.Middleware;
using PayRail.Api.OpenApi;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Infrastructure.Observability;
using StackExchange.Redis;

namespace PayRail.Api.Hosting;

/// <summary>API-layer service registrations. Application and Infrastructure register themselves.</summary>
internal static class ServiceCollectionExtensions
{
    /// <summary>OpenTelemetry <c>service.name</c> for traces, metrics and logs.</summary>
    public const string ServiceName = "payrail-bulk-payout-engine";

    public static IServiceCollection AddPayRailApi(this IServiceCollection services, IConfiguration configuration) =>
        services
            .AddPayRailHttp()
            .AddPayRailOpenApi()
            .AddPayRailEdge(configuration)
            .AddPayRailHealthChecks()
            .AddPayRailTelemetry(configuration);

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
        services.AddControllers()
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        return services;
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

    /// <summary>Traces and metrics; OTLP export only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set.</summary>
    private static IServiceCollection AddPayRailTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(ServiceName))
            .WithTracing(t => t
                .AddSource(PayRailTelemetry.SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation())
            .WithMetrics(m => m
                .AddMeter(PayRailTelemetry.SourceName)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.UseOtlpExporter();
        }

        return services;
    }
}
