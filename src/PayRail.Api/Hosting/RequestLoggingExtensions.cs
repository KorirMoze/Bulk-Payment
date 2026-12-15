using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Tenancy;
using Serilog;
using Serilog.Events;

namespace PayRail.Api.Hosting;

/// <summary>
/// One log event per HTTP request, for example <c>HTTP POST /api/v1/payout-batches responded 202 in 12.3 ms</c>,
/// with CorrelationId, TenantId and the controller action.
/// <list type="bullet">
/// <item>Health probes are Verbose (hidden by default).</item>
/// <item>4xx responses are Warning.</item>
/// <item>5xx responses and exceptions are Error.</item>
/// </list>
/// Only method, path and status are recorded: never headers (API keys, signatures), query strings or bodies.
/// The logger itself is set up by <c>AddPayRailObservability</c>, the same way for the API and the worker.
/// </summary>
internal static class RequestLoggingExtensions
{
    public static WebApplication UsePayRailRequestLogging(this WebApplication app)
    {
        app.UseSerilogRequestLogging(options =>
        {
            // The host's logger, not the static startup logger.
            options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();

            options.GetLevel = (http, _, exception) =>
                exception is not null || http.Response.StatusCode >= 500 ? LogEventLevel.Error
                : http.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ? LogEventLevel.Verbose
                : http.Response.StatusCode >= 400 ? LogEventLevel.Warning
                : LogEventLevel.Information;

            options.EnrichDiagnosticContext = (diagnostics, http) =>
            {
                diagnostics.Set("CorrelationId", CorrelationIdMiddleware.Get(http));

                if (http.RequestServices.GetService<ITenantContext>() is { HasTenant: true } tenant)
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
}
