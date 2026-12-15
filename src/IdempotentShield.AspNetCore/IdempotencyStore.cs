using System.Text.Json;
using System.Text.Json.Serialization;
using StackExchange.Redis;

namespace IdempotentShield.AspNetCore;

public enum BeginOutcome
{
    Started,
    InProgress,
    Completed,
    FingerprintMismatch,
}

public sealed record StoredResponse(int StatusCode, string? ContentType, string? Location, string? BodyBase64);

public sealed record BeginResult(BeginOutcome Outcome, string? LockToken, StoredResponse? Response);

public interface IIdempotencyStore
{
    Task<BeginResult> BeginAsync(string key, string fingerprint, TimeSpan lockTtl);

    Task<bool> CompleteAsync(string key, string lockToken, string fingerprint, StoredResponse? response, TimeSpan ttl);

    Task ReleaseAsync(string key, string lockToken);
}

/// <summary>
/// Redis implementation. All state transitions are single Lua scripts, so concurrent requests with the same key
/// see exactly one winner. The lock token fences late writers whose lock already expired.
/// </summary>
public sealed class RedisIdempotencyStore(IConnectionMultiplexer redis) : IIdempotencyStore
{
    private static readonly LuaScript BeginScript = LuaScript.Prepare("""
        local existing = redis.call('GET', @key)
        if not existing then
            redis.call('SET', @key, @value, 'PX', @ttl)
            return 'STARTED'
        end
        return existing
        """);

    private static readonly LuaScript CompleteScript = LuaScript.Prepare("""
        local existing = redis.call('GET', @key)
        if not existing then return 0 end
        local record = cjson.decode(existing)
        if record['t'] ~= @token then return 0 end
        redis.call('SET', @key, @value, 'PX', @ttl)
        return 1
        """);

    private static readonly LuaScript ReleaseScript = LuaScript.Prepare("""
        local existing = redis.call('GET', @key)
        if not existing then return 0 end
        local record = cjson.decode(existing)
        if record['t'] ~= @token then return 0 end
        redis.call('DEL', @key)
        return 1
        """);

    public async Task<BeginResult> BeginAsync(string key, string fingerprint, TimeSpan lockTtl)
    {
        var token = Guid.NewGuid().ToString("N");
        var value = JsonSerializer.Serialize(new Record("IN_PROGRESS", fingerprint, token, null), RecordContext.Default.Record);
        var result = (string?)await redis.GetDatabase().ScriptEvaluateAsync(
            BeginScript,
            new { key = (RedisKey)key, value, ttl = (long)lockTtl.TotalMilliseconds });

        if (result == "STARTED")
        {
            return new BeginResult(BeginOutcome.Started, token, null);
        }

        var existing = JsonSerializer.Deserialize(result!, RecordContext.Default.Record)!;
        if (!string.Equals(existing.H, fingerprint, StringComparison.Ordinal))
        {
            return new BeginResult(BeginOutcome.FingerprintMismatch, null, null);
        }

        return existing.S == "COMPLETED"
            ? new BeginResult(BeginOutcome.Completed, null, existing.R)
            : new BeginResult(BeginOutcome.InProgress, null, null);
    }

    public async Task<bool> CompleteAsync(string key, string lockToken, string fingerprint, StoredResponse? response, TimeSpan ttl)
    {
        var value = JsonSerializer.Serialize(new Record("COMPLETED", fingerprint, lockToken, response), RecordContext.Default.Record);
        var result = await redis.GetDatabase().ScriptEvaluateAsync(
            CompleteScript,
            new { key = (RedisKey)key, token = lockToken, value, ttl = (long)ttl.TotalMilliseconds });
        return (int)result == 1;
    }

    public Task ReleaseAsync(string key, string lockToken) =>
        redis.GetDatabase().ScriptEvaluateAsync(ReleaseScript, new { key = (RedisKey)key, token = lockToken });

    internal sealed record Record(
        [property: JsonPropertyName("s")] string S,
        [property: JsonPropertyName("h")] string H,
        [property: JsonPropertyName("t")] string T,
        [property: JsonPropertyName("r")] StoredResponse? R);
}

[JsonSerializable(typeof(RedisIdempotencyStore.Record))]
internal sealed partial class RecordContext : JsonSerializerContext;
