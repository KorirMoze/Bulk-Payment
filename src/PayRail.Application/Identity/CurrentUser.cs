using PayRail.Application.Abstractions.Identity;
using PayRail.Domain.Enums;

namespace PayRail.Application.Identity;

/// <summary>Scoped, settable current user. Set at most once per scope, by the API edge.</summary>
public sealed class CurrentUser : ICurrentUser
{
    private bool _isSet;

    public bool IsAuthenticated => _isSet;

    public Guid? UserId { get; private set; }

    public string Name { get; private set; } = "system";

    public IReadOnlySet<UserRole> Roles { get; private set; } = new HashSet<UserRole>();

    public string? IpAddress { get; private set; }

    public void Set(Guid? userId, string name, IReadOnlySet<UserRole> roles, string? ipAddress)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(roles);
        if (_isSet)
        {
            throw new InvalidOperationException("The current user has already been set for this scope.");
        }

        UserId = userId;
        Name = name;
        Roles = roles;
        IpAddress = ipAddress;
        _isSet = true;
    }

    /// <summary>For an unauthenticated request (sign-in, webhooks): no user, but the IP is kept for the audit trail.</summary>
    public void SetAnonymous(string? ipAddress) => IpAddress = ipAddress;
}
