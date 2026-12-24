using PayRail.Domain.Common;
using PayRail.Domain.Enums;

namespace PayRail.Domain.Entities;

/// <summary>
/// A person who signs in, or the service account behind an API key (§11.6.2). Created by <c>UserFactory</c>
/// (PayRail.Infrastructure/Factories); changed only through <see cref="Services.UserStateService"/>.
/// </summary>
public sealed class User : ITenantOwned
{
    internal User()
    {
        DisplayName = string.Empty;
        Roles = [];
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    /// <summary>Lower-case sign-in email, unique across tenants. <c>null</c> for service accounts.</summary>
    public string? Email { get; internal init; }

    public string DisplayName { get; internal set; }

    /// <summary>PBKDF2 hash with its own parameters. <c>null</c> for service accounts, which cannot sign in.</summary>
    public string? PasswordHash { get; internal set; }

    /// <summary>True for the account an API key acts as. Service accounts never sign in with a password.</summary>
    public bool IsServiceAccount { get; internal init; }

    public List<UserRole> Roles { get; internal set; }

    public bool Active { get; internal set; }

    /// <summary>Wrong passwords since the last successful sign-in or lockout.</summary>
    public int FailedSignInCount { get; internal set; }

    public DateTime? LockedUntilUtc { get; internal set; }

    public DateTime? LastSignInOnUtc { get; internal set; }

    public DateTime CreatedOnUtc { get; internal init; }

    public uint Version { get; private set; }
}
