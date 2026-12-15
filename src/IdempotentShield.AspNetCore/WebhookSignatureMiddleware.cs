using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IdempotentShield.AspNetCore;

/// <summary>
/// Endpoint metadata: the request must carry a valid provider webhook signature. Apply as
/// <c>[RequireWebhookSignature]</c> on a controller or action, or with <c>.RequireWebhookSignature()</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireWebhookSignatureAttribute : Attribute;

/// <summary>
/// Verifies <c>X-Signature: t={unix},v1={hex(HMAC-SHA256(secret, t + "." + body))}</c> with fixed-time comparison.
/// Accepts any configured secret for the provider (rotation) and any <c>v1</c> entry. Rejects timestamps outside
/// the tolerance (replay protection). Failures → 401 without detail about which check failed.
/// </summary>
public sealed class WebhookSignatureMiddleware(
    RequestDelegate next,
    IOptions<WebhookSignatureOptions> options,
    TimeProvider timeProvider,
    ILogger<WebhookSignatureMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<RequireWebhookSignatureAttribute>() is null)
        {
            await next(context);
            return;
        }

        var o = options.Value;
        var provider = context.GetRouteValue(o.ProviderRouteValue)?.ToString() ?? string.Empty;
        if (!o.Secrets.TryGetValue(provider, out var secrets) || secrets.Length == 0)
        {
            logger.LogWarning("Webhook for unknown provider {Provider}", provider);
            await IdempotencyMiddleware.ProblemAsync(context, StatusCodes.Status401Unauthorized, "Invalid signature", "The webhook signature could not be verified.");
            return;
        }

        if (context.Request.ContentLength > o.MaxBodyBytes)
        {
            await IdempotencyMiddleware.ProblemAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload too large", "Webhook body exceeds the limit.");
            return;
        }

        context.Request.EnableBuffering();
        var body = await ReadBodyAsync(context.Request, o.MaxBodyBytes, context.RequestAborted);
        context.Request.Body.Position = 0;

        if (body is null || !WebhookSignature.Verify(context.Request.Headers[o.SignatureHeader].ToString(), body, secrets, timeProvider.GetUtcNow(), o.Tolerance))
        {
            logger.LogWarning("Rejected webhook from {Provider}: signature verification failed", provider);
            await IdempotencyMiddleware.ProblemAsync(context, StatusCodes.Status401Unauthorized, "Invalid signature", "The webhook signature could not be verified.");
            return;
        }

        await next(context);
    }

    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, int max, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > max)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}

public static class WebhookSignature
{
    /// <summary>Builds a header value for <paramref name="body"/> (used by tests and outbound client webhooks).</summary>
    public static string Create(string secret, ReadOnlySpan<byte> body, DateTimeOffset timestamp)
    {
        var t = timestamp.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return $"t={t},v1={Convert.ToHexStringLower(Compute(secret, t, body))}";
    }

    public static bool Verify(string header, ReadOnlySpan<byte> body, IReadOnlyList<string> secrets, DateTimeOffset now, TimeSpan tolerance)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return false;
        }

        string? t = null;
        var signatures = new List<byte[]>();
        foreach (var part in header.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = part.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            var name = part[..separator];
            var value = part[(separator + 1)..];
            if (name == "t")
            {
                t = value;
            }
            else if (name == "v1" && value.Length == 64)
            {
                try
                {
                    signatures.Add(Convert.FromHexString(value));
                }
                catch (FormatException)
                {
                    // Ignore malformed entries.
                }
            }
        }

        if (t is null || signatures.Count == 0 || !long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var unix))
        {
            return false;
        }

        var signedAt = DateTimeOffset.FromUnixTimeSeconds(unix);
        if ((now - signedAt).Duration() > tolerance)
        {
            return false;
        }

        foreach (var secret in secrets)
        {
            var expected = Compute(secret, t, body);
            foreach (var signature in signatures)
            {
                if (CryptographicOperations.FixedTimeEquals(expected, signature))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static byte[] Compute(string secret, string timestamp, ReadOnlySpan<byte> body)
    {
        var prefix = Encoding.UTF8.GetBytes(timestamp + ".");
        var payload = new byte[prefix.Length + body.Length];
        prefix.CopyTo(payload, 0);
        body.CopyTo(payload.AsSpan(prefix.Length));
        return HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
    }
}
