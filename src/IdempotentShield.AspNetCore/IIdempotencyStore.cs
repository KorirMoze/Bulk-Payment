using System.Text.Json.Serialization;
using StackExchange.Redis;

namespace IdempotentShield.AspNetCore;

public interface IIdempotencyStore
{
    Task<BeginResult> BeginAsync(string key, string fingerprint, TimeSpan lockTtl);

    Task<bool> CompleteAsync(string key, string lockToken, string fingerprint, StoredResponse? response, TimeSpan ttl);

    Task ReleaseAsync(string key, string lockToken);
}
