namespace PayRail.Api.Identity;

/// <summary>
/// Access-token settings (section <c>Auth:Jwt</c>). <see cref="SigningKey"/> is a secret: user-secrets locally, a vault in
/// production, never appsettings. Development and Testing fall back to a random key per process (tokens then stop
/// working when the API restarts); any other environment refuses to start without one.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Auth:Jwt";

    public string Issuer { get; set; } = "payrail";

    public string Audience { get; set; } = "payrail-api";

    /// <summary>At least 32 bytes of UTF-8 text (HMAC-SHA256).</summary>
    public string? SigningKey { get; set; }

    /// <summary>TODO(decision): no refresh tokens yet, so people sign in again when this runs out.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(1);
}
