using System.Collections.Frozen;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Extensions.Options;
using PayRail.Api.Identity;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Identity;
using PayRail.Application.Tenancy;
using PayRail.Domain.Enums;

namespace PayRail.Api.Middleware;

public sealed class TenancyOptions
{
    public const string SectionName = "Tenancy";

    public string ApiKeyHeader { get; set; } = "X-Api-Key";

    /// <summary>
    /// Keys configured by deployment (bootstrap, tests), by their SHA-256 hex hash, never in clear text. Keys an admin
    /// issues through the API live in the <c>api_keys</c> table instead.
    /// </summary>
    public List<ApiKeyEntry> ApiKeys { get; set; } = [];
}

public sealed class ApiKeyEntry
{
    public static readonly UserRole[] DefaultRoles = [UserRole.Uploader, UserRole.Viewer];

    public string KeySha256 { get; set; } = string.Empty;

    public Guid TenantId { get; set; }

    public string? Name { get; set; }

    /// <summary>Roles the key acts with. Empty means <see cref="DefaultRoles"/>.</summary>
    public List<UserRole> Roles { get; set; } = [];
}

/// <summary>
/// The one place that decides who is calling (§11.6.1, §11.6.2), and sets <see cref="TenantContext"/> and
/// <see cref="CurrentUser"/> for the request:
/// <list type="number">
/// <item><b>Provider webhooks</b>: system scope; they authenticate by HMAC signature instead.</item>
/// <item><b>Sign-in</b> (<c>POST /api/v1/auth/login</c>): system scope with no user, because the tenant is not known
/// yet. The sign-in handler refuses to run in any other scope.</item>
/// <item><b>API key</b> header: a configured key (Tenancy:ApiKeys) or one issued through the API.</item>
/// <item><b>Bearer token</b> validated by the JWT handler: the user is reloaded (cached) for current roles and to
/// refuse deactivated users.</item>
/// </list>
/// Anything else under <c>/api</c> gets 401. What each caller may do is checked by the handlers.
/// </summary>
internal sealed class TenantResolutionMiddleware(
    RequestDelegate next,
    IOptions<TenancyOptions> options,
    IPrincipalLookup principals,
    ILogger<TenantResolutionMiddleware> logger)
{
    public const string WebhookPrefix = "/api/v1/webhooks";
    public const string SignInPath = "/api/v1/auth/login";

    private readonly FrozenDictionary<string, ApiKeyEntry> _configuredKeys = options.Value.ApiKeys
        .Where(k => k.TenantId != Guid.Empty && k.KeySha256.Length == 64)
        .ToFrozenDictionary(k => k.KeySha256.ToUpperInvariant(), k => k, StringComparer.Ordinal);

    public async Task InvokeAsync(HttpContext context, TenantContext tenant, CurrentUser currentUser)
    {
        var path = context.Request.Path;
        var ip = context.Connection.RemoteIpAddress?.ToString();

        if (path.StartsWithSegments(WebhookPrefix, StringComparison.OrdinalIgnoreCase)
            || (HttpMethods.IsPost(context.Request.Method) && path.Equals(SignInPath, StringComparison.OrdinalIgnoreCase)))
        {
            tenant.UseSystemScope();
            currentUser.SetAnonymous(ip);
            await next(context);
            return;
        }

        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var caller = await ResolveAsync(context);
        if (caller is null)
        {
            logger.LogWarning("Rejected request to {Path}: missing, unknown or expired credentials", path);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails =
                {
                    Status = 401,
                    Title = "Unauthorized",
                    Detail = $"Sign in and send 'Authorization: Bearer <token>', or send a valid '{options.Value.ApiKeyHeader}' header.",
                },
            });
            return;
        }

        tenant.SetTenant(caller.TenantId);
        currentUser.Set(caller.UserId, caller.Name, caller.Roles, ip);
        using (logger.BeginScope(new Dictionary<string, object> { ["TenantId"] = caller.TenantId, ["UserId"] = caller.UserId?.ToString() ?? caller.Name }))
        {
            await next(context);
        }
    }

    /// <summary>Hash of a presented API key (kept here for existing callers; see <see cref="ApiKeyHash"/>).</summary>
    public static string Hash(string apiKey) => ApiKeyHash.Compute(apiKey);

    private async Task<Caller?> ResolveAsync(HttpContext context)
    {
        var presented = context.Request.Headers[options.Value.ApiKeyHeader].ToString();
        if (presented.Length > 0)
        {
            if (presented.Length > 256)
            {
                return null;
            }

            var hash = ApiKeyHash.Compute(presented);
            if (_configuredKeys.TryGetValue(hash, out var configured))
            {
                var roles = (configured.Roles.Count > 0 ? configured.Roles : [.. ApiKeyEntry.DefaultRoles]).ToHashSet();
                return new Caller(configured.TenantId, null, configured.Name ?? "configured API key", roles);
            }

            var keyOwner = await principals.FindByApiKeyHashAsync(hash, context.RequestAborted);
            return keyOwner is null ? null : new Caller(keyOwner.TenantId, keyOwner.UserId, keyOwner.Name, keyOwner.Roles);
        }

        // UseAuthentication has already validated any bearer token (signature, issuer, audience, lifetime).
        if (context.User.Identity?.IsAuthenticated != true
            || !Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
            || !Guid.TryParse(context.User.FindFirst(JwtSettings.TenantClaim)?.Value, out var tenantId))
        {
            return null;
        }

        var user = await principals.FindUserAsync(userId, context.RequestAborted);
        return user is null || user.TenantId != tenantId ? null : new Caller(user.TenantId, user.UserId, user.Name, user.Roles);
    }

    private sealed record Caller(Guid TenantId, Guid? UserId, string Name, IReadOnlySet<UserRole> Roles);
}
