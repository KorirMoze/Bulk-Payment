using Microsoft.IdentityModel.Tokens;

namespace PayRail.Api.Identity;

/// <summary>The resolved signing key and claims settings, shared by the token issuer and the bearer validator.</summary>
public sealed record JwtSettings(string Issuer, string Audience, TimeSpan Lifetime, SymmetricSecurityKey SigningKey)
{
    public const string TenantClaim = "tid";
}
