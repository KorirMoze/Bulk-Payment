using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IdempotentShield.AspNetCore;

/// <summary>
/// Endpoint metadata: the endpoint requires an <c>Idempotency-Key</c>. Apply as <c>[RequireIdempotencyKey]</c> on a
/// controller or action, or with <c>.RequireIdempotencyKey()</c> on a Minimal API endpoint.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireIdempotencyKeyAttribute : Attribute;

/// <summary>
/// For endpoints marked with <see cref="RequireIdempotencyKeyAttribute"/>:
/// <list type="number">
/// <item>Require the key header (400 if missing or too long).</item>
/// <item>Fingerprint the request: SHA-256 over method, path and body. The body is streamed and buffered to disk
/// when large, so the handler can still read it.</item>
/// <item>Atomically take the IN_PROGRESS lock in Redis. Same key + in progress → 409. Same key + completed →
/// replay the stored response. Same key + different payload → 422.</item>
/// <item>Run the endpoint, capture the response, store it (non-5xx) or release the lock (5xx/exception) so the
/// client can retry.</item>
/// </list>
/// If Redis is unavailable the request fails closed with 503: money endpoints must not run unguarded.
/// </summary>
public sealed class IdempotencyMiddleware(RequestDelegate next, IOptions<IdempotencyOptions> options, ILogger<IdempotencyMiddleware> logger)
{
    public const string ReplayedHeader = "Idempotent-Replayed";

    public async Task InvokeAsync(HttpContext context)
    {
        // The store is resolved only for guarded endpoints, so a Redis outage never affects docs, health checks or reads.
        if (context.GetEndpoint()?.Metadata.GetMetadata<RequireIdempotencyKeyAttribute>() is null)
        {
            await next(context);
            return;
        }

        var o = options.Value;
        var key = context.Request.Headers[o.HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > o.MaxKeyLength)
        {
            await ProblemAsync(context, StatusCodes.Status400BadRequest, "Missing or invalid idempotency key",
                $"The '{o.HeaderName}' header is required (1-{o.MaxKeyLength} characters).");
            return;
        }

        var scope = o.ScopeResolver(context);
        if (scope is null)
        {
            await ProblemAsync(context, StatusCodes.Status401Unauthorized, "Unauthenticated", "The caller could not be identified.");
            return;
        }

        var redisKey = $"{o.RedisKeyPrefix}:{scope}:{context.Request.Path.Value}:{key}";
        var fingerprint = await FingerprintAsync(context.Request, context.RequestAborted);

        IIdempotencyStore store;
        BeginResult begin;
        try
        {
            store = context.RequestServices.GetRequiredService<IIdempotencyStore>();
            begin = await store.BeginAsync(redisKey, fingerprint, o.LockTtl);
        }
        catch (Exception ex) when (ex is StackExchange.Redis.RedisException or TimeoutException)
        {
            logger.LogError(ex, "Idempotency store unavailable; rejecting request");
            await ProblemAsync(context, StatusCodes.Status503ServiceUnavailable, "Idempotency store unavailable", "Retry later with the same idempotency key.");
            return;
        }

        switch (begin.Outcome)
        {
            case BeginOutcome.InProgress:
                await ProblemAsync(context, StatusCodes.Status409Conflict, "Request in progress",
                    "A request with this idempotency key is still being processed. Retry later.");
                return;
            case BeginOutcome.FingerprintMismatch:
                await ProblemAsync(context, StatusCodes.Status422UnprocessableEntity, "Idempotency key reused",
                    "This idempotency key was already used with a different request payload.");
                return;
            case BeginOutcome.Completed:
                await ReplayAsync(context, begin.Response);
                return;
        }

        await ExecuteAndStoreAsync(context, store, redisKey, fingerprint, begin.LockToken!, o);
    }

    private async Task ExecuteAndStoreAsync(HttpContext context, IIdempotencyStore store, string redisKey, string fingerprint, string token, IdempotencyOptions o)
    {
        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context);
        }
        catch
        {
            context.Response.Body = originalBody;
            await SafeReleaseAsync(store, redisKey, token);
            throw;
        }

        context.Response.Body = originalBody;
        buffer.Position = 0;

        if (context.Response.StatusCode >= 500)
        {
            await SafeReleaseAsync(store, redisKey, token);
        }
        else
        {
            var stored = buffer.Length <= o.MaxStoredResponseBytes
                ? new StoredResponse(
                    context.Response.StatusCode,
                    context.Response.ContentType,
                    context.Response.Headers.Location.ToString() is { Length: > 0 } location ? location : null,
                    Convert.ToBase64String(buffer.ToArray()))
                : null;
            try
            {
                if (!await store.CompleteAsync(redisKey, token, fingerprint, stored, o.ResponseTtl))
                {
                    logger.LogWarning("Idempotency lock for {Key} expired before completion", redisKey);
                }
            }
            catch (Exception ex) when (ex is StackExchange.Redis.RedisException or TimeoutException)
            {
                logger.LogError(ex, "Failed to store idempotent response for {Key}", redisKey);
            }
        }

        await buffer.CopyToAsync(originalBody, context.RequestAborted);
    }

    private async Task SafeReleaseAsync(IIdempotencyStore store, string redisKey, string token)
    {
        try
        {
            await store.ReleaseAsync(redisKey, token);
        }
        catch (Exception ex) when (ex is StackExchange.Redis.RedisException or TimeoutException)
        {
            logger.LogError(ex, "Failed to release idempotency lock {Key}; it will expire", redisKey);
        }
    }

    private static async Task ReplayAsync(HttpContext context, StoredResponse? response)
    {
        if (response?.BodyBase64 is null)
        {
            await ProblemAsync(context, StatusCodes.Status409Conflict, "Request already processed",
                "This idempotency key was already used; the original response is not available for replay.");
            return;
        }

        context.Response.StatusCode = response.StatusCode;
        context.Response.Headers[ReplayedHeader] = "true";
        if (response.ContentType is not null)
        {
            context.Response.ContentType = response.ContentType;
        }

        if (response.Location is not null)
        {
            context.Response.Headers.Location = response.Location;
        }

        await context.Response.Body.WriteAsync(Convert.FromBase64String(response.BodyBase64), context.RequestAborted);
    }

    /// <summary>
    /// SHA-256 over method, path and payload. Multipart bodies are hashed part by part (headers + content), never as raw
    /// bytes: clients pick a fresh random boundary on every retry, and that must not look like a different payload.
    /// </summary>
    private static async Task<string> FingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{request.Method} {request.Path.Value}\n"));

        if (MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            && mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            && HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is { Length: > 0 } boundary)
        {
            var reader = new MultipartReader(boundary, request.Body);
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                AppendField(hash, "part");
                AppendField(hash, section.ContentDisposition ?? string.Empty);
                AppendField(hash, section.ContentType ?? string.Empty);
                await AppendStreamAsync(hash, section.Body, cancellationToken);
            }
        }
        else
        {
            AppendField(hash, request.ContentType ?? string.Empty);
            await AppendStreamAsync(hash, request.Body, cancellationToken);
        }

        request.Body.Position = 0;
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Length-prefixed so field boundaries cannot be shifted to forge a collision.</summary>
    private static void AppendField(IncrementalHash hash, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }

    private static async Task AppendStreamAsync(IncrementalHash hash, Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[81_920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            total += read;
        }

        hash.AppendData(BitConverter.GetBytes(total));
    }

    internal static Task ProblemAsync(HttpContext context, int status, string title, string detail)
    {
        context.Response.StatusCode = status;
        var problems = context.RequestServices.GetService<IProblemDetailsService>();
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Instance = context.Request.Path };
        return problems is not null
            ? problems.WriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem }).AsTask()
            : context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json");
    }
}
