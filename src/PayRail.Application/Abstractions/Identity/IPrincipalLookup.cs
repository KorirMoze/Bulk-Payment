namespace PayRail.Application.Abstractions.Identity;

/// <summary>
/// Finds who a credential belongs to before the tenant is known, so it reads across tenants (system scope) and must
/// only be called by the API edge. Results are cached briefly; call the <c>Invalidate</c> methods after changing a
/// user or revoking a key so this process sees the change at once (other API instances see it when the cache expires).
/// </summary>
public interface IPrincipalLookup
{
    /// <summary>The active service account behind an unrevoked key, or <c>null</c>.</summary>
    Task<PrincipalSnapshot?> FindByApiKeyHashAsync(string keySha256, CancellationToken cancellationToken);

    /// <summary>The user with current roles, or <c>null</c> if missing or deactivated.</summary>
    Task<PrincipalSnapshot?> FindUserAsync(Guid userId, CancellationToken cancellationToken);

    void InvalidateUser(Guid userId);

    void InvalidateApiKey(string keySha256);
}
