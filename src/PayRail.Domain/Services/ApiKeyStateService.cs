using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;

namespace PayRail.Domain.Services;

/// <summary>The rules for an <see cref="ApiKey"/>: it can be revoked once, and never un-revoked.</summary>
public static class ApiKeyStateService
{
    public static bool IsActive(ApiKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.RevokedOnUtc is null;
    }

    public static void Revoke(ApiKey key, DateTime revokedOnUtc)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.RevokedOnUtc is not null)
        {
            throw new DomainException("The API key is already revoked.");
        }

        key.RevokedOnUtc = revokedOnUtc;
    }
}
