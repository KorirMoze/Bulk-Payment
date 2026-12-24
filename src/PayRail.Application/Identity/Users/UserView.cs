using PayRail.Domain.Entities;
using PayRail.Domain.Enums;

namespace PayRail.Application.Identity.Users;

public sealed record UserView(
    Guid Id,
    string? Email,
    string DisplayName,
    IReadOnlyList<UserRole> Roles,
    bool Active,
    DateTime? LockedUntilUtc,
    DateTime? LastSignInOnUtc,
    DateTime CreatedOnUtc)
{
    public static UserView From(User user) => new(
        user.Id,
        user.Email,
        user.DisplayName,
        user.Roles.ToList(),
        user.Active,
        user.LockedUntilUtc,
        user.LastSignInOnUtc,
        user.CreatedOnUtc);
}
