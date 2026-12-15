using Microsoft.AspNetCore.Http;

namespace IdempotentShield.AspNetCore;

public sealed class IdempotencyOptions
{
    public const string SectionName = "IdempotentShield";

    public string HeaderName { get; set; } = "Idempotency-Key";

    public int MaxKeyLength { get; set; } = 128;

    /// <summary>How long a request holds the IN_PROGRESS lock (should exceed the slowest request).</summary>
    public TimeSpan LockTtl { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>How long a completed response is kept for replay.</summary>
    public TimeSpan ResponseTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Responses larger than this are not stored; the key is still marked completed (replay → 409).</summary>
    public int MaxStoredResponseBytes { get; set; } = 64 * 1024;

    public string RedisKeyPrefix { get; set; } = "idem";

    /// <summary>
    /// Namespaces keys per caller (e.g. tenant id) so two clients can use the same key value safely.
    /// Return null to reject the request as unauthenticated.
    /// </summary>
    public Func<HttpContext, string?> ScopeResolver { get; set; } = _ => "global";
}

public sealed class WebhookSignatureOptions
{
    public const string SectionName = "IdempotentShield:Webhooks";

    public string SignatureHeader { get; set; } = "X-Signature";

    /// <summary>Maximum clock skew between the signature timestamp and now (§7.2: at most 5 minutes).</summary>
    public TimeSpan Tolerance { get; set; } = TimeSpan.FromMinutes(5);

    public int MaxBodyBytes { get; set; } = 1024 * 1024;

    /// <summary>Signing secrets per provider code. Several entries allow rotation. Never logged.</summary>
    public Dictionary<string, string[]> Secrets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Route value holding the provider code.</summary>
    public string ProviderRouteValue { get; set; } = "providerCode";
}
