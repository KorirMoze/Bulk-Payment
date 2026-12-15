using System.Text.Json.Serialization;
using IdempotentShield.AspNetCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using PayRail.Api;
using PayRail.Api.Endpoints;
using PayRail.Api.Middleware;
using PayRail.Api.OpenApi;
using PayRail.Application;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Infrastructure;
using PayRail.Infrastructure.Observability;
using PayRail.Infrastructure.Persistence;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions["correlationId"] = CorrelationIdMiddleware.Get(context.HttpContext);
    context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
});
builder.Services.AddExceptionHandler<ProblemDetailsExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<ApiKeySecurityTransformer>();
    options.AddOperationTransformer<ApiKeySecurityTransformer>();
    options.AddOperationTransformer<EdgeHeadersOperationTransformer>();
});

builder.Services.AddPayRailApplication();
builder.Services.AddPayRailInfrastructure(builder.Configuration);

builder.Services.Configure<TenancyOptions>(builder.Configuration.GetSection(TenancyOptions.SectionName));
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(builder.Configuration.GetConnectionString("Redis")
        ?? throw new InvalidOperationException("Connection string 'Redis' is not configured.")));
builder.Services.AddIdempotentShield(builder.Configuration, options => options.ScopeResolver = http =>
{
    var tenant = http.RequestServices.GetRequiredService<ITenantContext>();
    return tenant.HasTenant ? tenant.TenantId.ToString("N") : null;
});

builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("postgres", tags: ["ready"]);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("payrail-bulk-payout-engine"))
    .WithTracing(t => t
        .AddSource(PayRailTelemetry.SourceName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation())
    .WithMetrics(m => m
        .AddMeter(PayRailTelemetry.SourceName)
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation());
if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
{
    builder.Services.AddOpenTelemetry().UseOtlpExporter();
}

var app = builder.Build();

// Opt-in for local/dev: production runs migrations as a separate, privileged deployment step.
if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await PersistenceSetup.MigrateAsync(
        app.Configuration.GetConnectionString("PayRailAdmin")
            ?? throw new InvalidOperationException("Connection string 'PayRailAdmin' is required when Database:MigrateOnStartup is true."));
}

if (app.Environment.IsDevelopment())
{
    await DevelopmentSeeder.SeedAsync(app.Services, app.Configuration, app.Logger);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<TenantResolutionMiddleware>();
app.UseRouting();
app.UseIdempotentShield();

// API docs: on in Development; elsewhere only when OpenApi:Enabled is set explicitly.
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("OpenApi:Enabled"))
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "PayRail API v1");
        options.DocumentTitle = "PayRail API";
        options.EnablePersistAuthorization();
    });
}

app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });

var api = app.MapGroup("/api/v1");
api.MapPayoutBatchEndpoints();
api.MapAccountEndpoints();
api.MapWebhookEndpoints();

await app.RunAsync();

/// <summary>Entry point; public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;

internal sealed class DatabaseHealthCheck(PayRailDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("PostgreSQL unreachable");
}
