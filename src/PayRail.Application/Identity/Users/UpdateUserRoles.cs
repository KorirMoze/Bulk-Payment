using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;

namespace PayRail.Application.Identity.Users;

public sealed record UpdateUserRolesCommand(Guid UserId, IReadOnlyList<UserRole> Roles);

/// <summary>Replaces a person's roles. Admins cannot remove their own Admin role, so a tenant never locks itself out.</summary>
public sealed class UpdateUserRolesHandler(
    ICurrentUser currentUser,
    IPermissionChecker permissions,
    IUserRepository users,
    IPrincipalLookup principals,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork) : ICommandHandler<UpdateUserRolesCommand, UserView>
{
    public async Task<UserView> HandleAsync(UpdateUserRolesCommand command, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageUsers);
        var user = await users.GetAsync(command.UserId, cancellationToken);
        if (user is null || user.IsServiceAccount)
        {
            throw new NotFoundException("User", command.UserId);
        }

        if (user.Id == currentUser.UserId && user.Roles.Contains(UserRole.Admin) && !command.Roles.Contains(UserRole.Admin))
        {
            throw new DomainException("You cannot remove your own Admin role.");
        }

        var before = user.Roles.Select(r => r.ToString()).ToList();
        UserStateService.AssignRoles(user, command.Roles);
        auditTrail.Record("user.roles_changed", "user", user.Id.ToString("D"), new { Roles = before }, new { Roles = user.Roles.Select(r => r.ToString()) });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        principals.InvalidateUser(user.Id);
        return UserView.From(user);
    }
}
