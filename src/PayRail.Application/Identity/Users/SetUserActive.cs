using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;

namespace PayRail.Application.Identity.Users;

public sealed record SetUserActiveCommand(Guid UserId, bool Active);

/// <summary>
/// Deactivates or reactivates a person. A deactivated user's tokens stop working at once in this process and within
/// the principal cache lifetime elsewhere. Admins cannot deactivate themselves.
/// </summary>
public sealed class SetUserActiveHandler(
    ICurrentUser currentUser,
    IPermissionChecker permissions,
    IUserRepository users,
    IPrincipalLookup principals,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork) : ICommandHandler<SetUserActiveCommand, UserView>
{
    public async Task<UserView> HandleAsync(SetUserActiveCommand command, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageUsers);
        var user = await users.GetAsync(command.UserId, cancellationToken);
        if (user is null || user.IsServiceAccount)
        {
            throw new NotFoundException("User", command.UserId);
        }

        if (command.Active)
        {
            UserStateService.Reactivate(user);
        }
        else
        {
            if (user.Id == currentUser.UserId)
            {
                throw new DomainException("You cannot deactivate yourself.");
            }

            UserStateService.Deactivate(user);
        }

        auditTrail.Record(command.Active ? "user.reactivated" : "user.deactivated", "user", user.Id.ToString("D"));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        principals.InvalidateUser(user.Id);
        return UserView.From(user);
    }
}
