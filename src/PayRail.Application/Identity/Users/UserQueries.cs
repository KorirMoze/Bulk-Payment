using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Common;

namespace PayRail.Application.Identity.Users;

public sealed record GetCurrentUserQuery;

public sealed record ListUsersQuery;

/// <summary>Any authenticated caller may ask who they are.</summary>
public sealed class GetCurrentUserHandler(ITenantContext tenant, ICurrentUser currentUser, IUserRepository users)
    : IQueryHandler<GetCurrentUserQuery, CurrentUserView>
{
    public async Task<CurrentUserView> HandleAsync(GetCurrentUserQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated)
        {
            throw new AuthenticationFailedException("Sign in first.");
        }

        var user = currentUser.UserId is { } id ? await users.GetAsync(id, cancellationToken) : null;
        var roles = currentUser.Roles.Order().ToList();
        return new CurrentUserView(
            tenant.TenantId,
            currentUser.UserId,
            currentUser.Name,
            user?.Email,
            roles,
            RolePermissions.For(roles).Order().ToList());
    }
}

public sealed class ListUsersHandler(IPermissionChecker permissions, IUserRepository users) : IQueryHandler<ListUsersQuery, IReadOnlyList<UserView>>
{
    public async Task<IReadOnlyList<UserView>> HandleAsync(ListUsersQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageUsers);
        return (await users.ListPeopleAsync(cancellationToken)).Select(UserView.From).ToList();
    }
}
