using System.Diagnostics;

namespace PayRail.Api.Middleware;

/// <summary>
/// Reads <c>X-Correlation-Id</c> (generates one if missing or not a GUID), echoes it on the response, tags the
/// current trace, and opens a logging scope for the rest of the request.
/// </summary>
internal sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";
    private const string ItemKey = "PayRail.CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = Guid.TryParse(context.Request.Headers[HeaderName], out var parsed) && parsed != Guid.Empty
            ? parsed
            : Guid.CreateVersion7();

        context.Items[ItemKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId.ToString("D");
        Activity.Current?.SetTag("payrail.correlation_id", correlationId);

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }

    public static Guid Get(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) && value is Guid id ? id : Guid.CreateVersion7();
}
