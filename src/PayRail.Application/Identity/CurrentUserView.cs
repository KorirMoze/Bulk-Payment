using PayRail.Domain.Enums;

namespace PayRail.Application.Identity;

/// <summary>Who the caller is and what they may do; the web app uses it to show or hide actions.</summary>
public sealed record CurrentUserView(
    Guid TenantId,
    Guid? UserId,
    string Name,
    string? Email,
    IReadOnlyList<UserRole> Roles,
    IReadOnlyList<Permission> Permissions);
