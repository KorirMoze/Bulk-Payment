using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;

namespace PayRail.Domain.Services;

/// <summary>
/// The rules for a <see cref="User"/>: roles, activation, and sign-in lockout. After
/// <see cref="MaxFailedSignIns"/> wrong passwords in a row the account locks for <see cref="LockoutDuration"/>.
/// </summary>
public static class UserStateService
{
    public const int MaxFailedSignIns = 5;

    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    /// <summary>Replaces the user's roles. At least one role; duplicates are removed.</summary>
    public static void AssignRoles(User user, IEnumerable<UserRole> roles)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.Roles = NormalizeRoles(roles);
    }

    /// <summary>Distinct, defined, sorted roles; throws when there are none. Used by the factory too.</summary>
    public static List<UserRole> NormalizeRoles(IEnumerable<UserRole> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        var normalized = roles.Distinct().Order().ToList();
        if (normalized.Count == 0)
        {
            throw new DomainException("A user needs at least one role.");
        }

        if (normalized.Any(r => !Enum.IsDefined(r)))
        {
            throw new DomainException("Unknown role.");
        }

        return normalized;
    }

    public static void Deactivate(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.Active)
        {
            throw new DomainException("The user is already deactivated.");
        }

        user.Active = false;
    }

    /// <summary>Reactivates the user and clears any lockout.</summary>
    public static void Reactivate(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Active)
        {
            throw new DomainException("The user is already active.");
        }

        user.Active = true;
        user.FailedSignInCount = 0;
        user.LockedUntilUtc = null;
    }

    /// <summary>Whether a password sign-in may even be attempted: an active person, not locked out.</summary>
    public static bool CanSignIn(User user, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user is { Active: true, IsServiceAccount: false, PasswordHash: not null }
            && (user.LockedUntilUtc is null || user.LockedUntilUtc <= nowUtc);
    }

    /// <summary>Counts a wrong password. Returns <c>true</c> when this attempt locked the account.</summary>
    public static bool RecordFailedSignIn(User user, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.FailedSignInCount++;
        if (user.FailedSignInCount < MaxFailedSignIns)
        {
            return false;
        }

        user.FailedSignInCount = 0;
        user.LockedUntilUtc = nowUtc + LockoutDuration;
        return true;
    }

    public static void RecordSuccessfulSignIn(User user, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!CanSignIn(user, nowUtc))
        {
            throw new DomainException("This user cannot sign in.");
        }

        user.FailedSignInCount = 0;
        user.LockedUntilUtc = null;
        user.LastSignInOnUtc = nowUtc;
    }

    /// <summary>Stores a new password hash (a password change, or a rehash with stronger parameters).</summary>
    public static void SetPasswordHash(User user, string passwordHash)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        if (user.IsServiceAccount)
        {
            throw new DomainException("Service accounts have no password.");
        }

        user.PasswordHash = passwordHash;
    }
}
