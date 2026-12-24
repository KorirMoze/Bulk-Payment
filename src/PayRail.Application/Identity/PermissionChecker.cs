using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Common;

namespace PayRail.Application.Identity;

public sealed class PermissionChecker(ICurrentUser currentUser) : IPermissionChecker
{
    public bool Has(Permission permission) =>
        currentUser.IsAuthenticated && RolePermissions.For(currentUser.Roles).Contains(permission);

    public void Demand(Permission permission)
    {
        if (!currentUser.IsAuthenticated)
        {
            throw new AuthenticationFailedException("Sign in first.");
        }

        if (!Has(permission))
        {
            throw new ForbiddenException($"Your roles do not allow this ({permission}).");
        }
    }
}
