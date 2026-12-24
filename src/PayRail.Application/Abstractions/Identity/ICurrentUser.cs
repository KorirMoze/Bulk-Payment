using PayRail.Domain.Enums;

namespace PayRail.Application.Abstractions.Identity;

/// <summary>
/// Who is making the current request (§11.6.2): a signed-in person, or the service account behind an API key. Set by
/// the API edge next to <c>ITenantContext</c>. Background workers and provider webhooks have no current user.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>The user id; <c>null</c> for a key configured in appsettings, which has no user row.</summary>
    Guid? UserId { get; }

    /// <summary>Display name (or key name), for audit entries and logs.</summary>
    string Name { get; }

    IReadOnlySet<UserRole> Roles { get; }

    string? IpAddress { get; }
}
