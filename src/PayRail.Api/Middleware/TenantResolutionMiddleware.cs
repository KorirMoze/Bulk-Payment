using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Tenancy;

namespace PayRail.Api.Middleware;

public sealed class TenancyOptions
{
    public const string SectionName = "Tenancy";

    public string ApiKeyHeader { get; set; } = "X-Api-Key";

    /// <summary>API keys are configured by their SHA-256 hex hash, never in clear text.</summary>
    public List<ApiKeyEntry> ApiKeys { get; set; } = [];
}

public sealed class ApiKeyEntry
{
    public string KeySha256 { get; set; } = string.Empty;

    public Guid TenantId { get; set; }

    public string? Name { get; set; }
}

/// <summary>
/// Resolves <see cref="ITenantContext"/> from the API key (§11.6.1). Tenant endpoints without a valid key get 401.
/// Provider webhooks run in system scope: they authenticate by HMAC signature instead.
/// TODO(decision): JWT bearer tokens as an alternative credential.
/// </summary>
internal sealed class TenantResolutionMiddleware(RequestDelegate next, IOptions<TenancyOptions> options, ILogger<TenantResolutionMiddleware> logger)
{
    public const string WebhookPrefix = "/api/v1/webhooks";

    private readonly FrozenDictionary<string, Guid> _tenantsByKeyHash = options.Value.ApiKeys
        .Where(k => k.TenantId != Guid.Empty && k.KeySha256.Length == 64)
        .ToFrozenDictionary(k => k.KeySha256.ToUpperInvariant(), k => k.TenantId, StringComparer.Ordinal);

    public async Task InvokeAsync(HttpContext context, TenantContext tenant)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments(WebhookPrefix, StringComparison.OrdinalIgnoreCase))
        {
            tenant.UseSystemScope();
            await next(context);
            return;
        }

        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var presented = context.Request.Headers[options.Value.ApiKeyHeader].ToString();
        if (presented.Length is 0 or > 256 || !_tenantsByKeyHash.TryGetValue(Hash(presented), out var tenantId))
        {
            logger.LogWarning("Rejected request to {Path}: missing or unknown API key", path);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = { Status = 401, Title = "Unauthorized", Detail = $"A valid '{options.Value.ApiKeyHeader}' header is required." },
            });
            return;
        }

        tenant.SetTenant(tenantId);
        using (logger.BeginScope(new Dictionary<string, object> { ["TenantId"] = tenantId }))
        {
            await next(context);
        }
    }

    public static string Hash(string apiKey) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
}
