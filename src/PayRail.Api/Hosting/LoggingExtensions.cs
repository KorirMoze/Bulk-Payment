using System.Globalization;
using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Tenancy;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Sinks.OpenTelemetry;

namespace PayRail.Api.Hosting;

/// <summary>
/// Serilog for the API host and the background workers it runs.
/// <list type="bullet">
/// <item>Levels and overrides come from the <c>Serilog</c> configuration section. Sinks are wired here so every
/// environment gets the same shape.</item>
/// <item>Console output is human-readable in Development and compact JSON elsewhere (container log collectors).</item>
/// <item>Logs go over OTLP (Seq) when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set, next to traces and metrics, with
/// trace/span ids attached.</item>
/// <item><c>ILogger.BeginScope</c> scopes (CorrelationId, TenantId, EventId, Consumer, BatchId) become event properties.</item>
/// </list>
/// Secrets, API keys and unmasked recipients are never logged (§7.4). Request logging records method, path and status
/// only: no headers, query strings or bodies.
/// </summary>
internal static class LoggingExtensions
{
    private const string DevelopmentTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}{CorrelationIdSuffix}: {Message:lj}{NewLine}{Exception}";

    /// <summary>Console logger for failures before the host (and its configured logger) exists.</summary>
    public static Serilog.ILogger CreateStartupLogger() =>
        new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();

    public static WebApplicationBuilder AddPayRailSerilog(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var environment = builder.Environment;

        // preserveStaticLogger: the host owns its logger; parallel test hosts never share or dispose a static one.
        builder.Services.AddSerilog(
            logger =>
            {
                logger
                    .ReadFrom.Configuration(configuration)
                    .Enrich.FromLogContext()
                    .Enrich.WithProperty("Application", ServiceCollectionExtensions.ServiceName)
                    .Enrich.WithProperty("Environment", environment.EnvironmentName);

                if (environment.IsDevelopment())
                {
                    // The display-only suffix property stays on this sink; JSON and OTLP get the plain CorrelationId.
                    logger.WriteTo.Logger(console => console
                        .Enrich.With<CorrelationIdSuffixEnricher>()
                        .WriteTo.Console(outputTemplate: DevelopmentTemplate, formatProvider: CultureInfo.InvariantCulture));
                }
                else
                {
                    logger.WriteTo.Console(new RenderedCompactJsonFormatter());
                }

                if (configuration["OTEL_EXPORTER_OTLP_ENDPOINT"] is { Length: > 0 } endpoint)
                {
                    var grpc = string.Equals(configuration["OTEL_EXPORTER_OTLP_PROTOCOL"], "grpc", StringComparison.OrdinalIgnoreCase);
                    logger.WriteTo.OpenTelemetry(options =>
                    {
                        options.Protocol = grpc ? OtlpProtocol.Grpc : OtlpProtocol.HttpProtobuf;
                        options.Endpoint = grpc ? endpoint : $"{endpoint.TrimEnd('/')}/v1/logs";
                        options.ResourceAttributes = new Dictionary<string, object>
                        {
                            ["service.name"] = ServiceCollectionExtensions.ServiceName,
                            ["deployment.environment"] = environment.EnvironmentName,
                        };
                    });
                }
            },
            preserveStaticLogger: true);

        return builder;
    }

    /// <summary>
    /// One structured event per request: <c>HTTP POST /api/v1/payout-batches responded 202 in 12.3 ms</c>, with
    /// CorrelationId and TenantId. Health probes are Verbose; 4xx are Warning; 5xx and exceptions are Error.
    /// </summary>
    public static WebApplication UsePayRailRequestLogging(this WebApplication app)
    {
        app.UseSerilogRequestLogging(options =>
        {
            // The host's logger, not the static startup logger (preserveStaticLogger keeps those separate).
            options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
            options.GetLevel = (http, _, exception) =>
                exception is not null || http.Response.StatusCode >= 500 ? LogEventLevel.Error
                : http.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ? LogEventLevel.Verbose
                : http.Response.StatusCode >= 400 ? LogEventLevel.Warning
                : LogEventLevel.Information;

            options.EnrichDiagnosticContext = (diagnostics, http) =>
            {
                diagnostics.Set("CorrelationId", CorrelationIdMiddleware.Get(http));
                var tenant = http.RequestServices.GetService<ITenantContext>();
                if (tenant is { HasTenant: true })
                {
                    diagnostics.Set("TenantId", tenant.TenantId);
                }

                if (http.GetEndpoint()?.DisplayName is { } endpoint)
                {
                    diagnostics.Set("Endpoint", endpoint);
                }
            };
        });
        return app;
    }

    /// <summary>Adds " (correlationId)" for the Development console template when a CorrelationId is present.</summary>
    private sealed class CorrelationIdSuffixEnricher : Serilog.Core.ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, Serilog.Core.ILogEventPropertyFactory propertyFactory)
        {
            var suffix = logEvent.Properties.TryGetValue("CorrelationId", out var value) && value is ScalarValue { Value: not null } scalar
                ? $" ({scalar.Value})"
                : string.Empty;
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationIdSuffix", suffix));
        }
    }
}
