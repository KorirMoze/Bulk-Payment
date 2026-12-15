using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IdempotentShield.AspNetCore;

/// <summary>Endpoint metadata: the endpoint requires an <c>Idempotency-Key</c>.</summary>
public sealed class RequireIdempotencyMetadata;

/// <summary>
/// For endpoints marked with <see cref="RequireIdempotencyMetadata"/>:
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

    public async Task InvokeAsync(HttpContext context, IIdempotencyStore store)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<RequireIdempotencyMetadata>() is null)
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

        BeginResult begin;
        try
        {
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

    private static async Task<string> FingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(System.Text.Encoding.UTF8.GetBytes($"{request.Method} {request.Path.Value}\n"));
        var buffer = new byte[81_920];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            hash.AppendData(buffer, 0, read);
        }

        request.Body.Position = 0;
        return Convert.ToHexString(hash.GetHashAndReset());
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
