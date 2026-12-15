using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Sinks.OpenTelemetry;

namespace PayRail.Infrastructure.Observability;

/// <summary>
/// Logging, tracing and metrics, set up the same way for every PayRail process (API and worker).
/// <list type="bullet">
/// <item><b>Logs</b> (Serilog): levels come from the <c>Serilog</c> configuration section. The console is readable in
/// Development and compact JSON elsewhere. <c>ILogger.BeginScope</c> values (CorrelationId, TenantId, EventId, …)
/// become searchable properties.</item>
/// <item><b>Traces and metrics</b> (OpenTelemetry): our own ActivitySource and Meter, outgoing HTTP calls, and .NET
/// runtime metrics.</item>
/// <item><b>Export</b>: logs, traces and metrics go over OTLP (Seq locally) only when
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set. All three share the same <c>service.name</c>.</item>
/// </list>
/// Secrets, API keys and unmasked recipients are never logged (§7.4).
/// </summary>
public static class ObservabilitySetup
{
    private const string DevelopmentTemplate =
        "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}{CorrelationIdSuffix}: {Message:lj}{NewLine}{Exception}";

    /// <summary>A plain console logger for failures that happen before the host and its real logger exist.</summary>
    public static Serilog.ILogger CreateStartupLogger() =>
        new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.Console(formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();

    /// <param name="builder">The web or generic host builder.</param>
    /// <param name="serviceName">How this process appears in logs and traces, e.g. <c>payrail-api</c>.</param>
    public static TBuilder AddPayRailObservability<TBuilder>(this TBuilder builder, string serviceName)
        where TBuilder : IHostApplicationBuilder
    {
        var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        var useGrpc = string.Equals(builder.Configuration["OTEL_EXPORTER_OTLP_PROTOCOL"], "grpc", StringComparison.OrdinalIgnoreCase);

        builder.Services.AddSerilog(
            logger => ConfigureLogger(logger, builder.Configuration, builder.Environment, serviceName, otlpEndpoint, useGrpc),
            preserveStaticLogger: true); // each host owns its logger, so parallel test hosts never share a static one

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceNamespace: "payrail"))
            .WithTracing(tracing => tracing
                .AddSource(PayRailTelemetry.SourceName)
                .AddHttpClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddMeter(PayRailTelemetry.SourceName)
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation());

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            telemetry.UseOtlpExporter();
        }

        return builder;
    }

    private static void ConfigureLogger(
        LoggerConfiguration logger,
        IConfiguration configuration,
        IHostEnvironment environment,
        string serviceName,
        string? otlpEndpoint,
        bool useGrpc)
    {
        logger
            .ReadFrom.Configuration(configuration)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", serviceName)
            .Enrich.WithProperty("Environment", environment.EnvironmentName);

        if (environment.IsDevelopment())
        {
            // The display-only suffix stays on this sink; JSON and OTLP keep the plain CorrelationId property.
            logger.WriteTo.Logger(console => console
                .Enrich.With<CorrelationIdSuffixEnricher>()
                .WriteTo.Console(outputTemplate: DevelopmentTemplate, formatProvider: CultureInfo.InvariantCulture));
        }
        else
        {
            logger.WriteTo.Console(new RenderedCompactJsonFormatter());
        }

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            logger.WriteTo.OpenTelemetry(options =>
            {
                options.Protocol = useGrpc ? OtlpProtocol.Grpc : OtlpProtocol.HttpProtobuf;
                options.Endpoint = useGrpc ? otlpEndpoint : $"{otlpEndpoint.TrimEnd('/')}/v1/logs";
                options.ResourceAttributes = new Dictionary<string, object>
                {
                    ["service.name"] = serviceName,
                    ["service.namespace"] = "payrail",
                    ["deployment.environment"] = environment.EnvironmentName,
                };
            });
        }
    }

    /// <summary>Adds " (correlationId)" for the Development console template when a CorrelationId is present.</summary>
    private sealed class CorrelationIdSuffixEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            var suffix = logEvent.Properties.TryGetValue("CorrelationId", out var value) && value is ScalarValue { Value: not null } scalar
                ? $" ({scalar.Value})"
                : string.Empty;
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("CorrelationIdSuffix", suffix));
        }
    }
}
