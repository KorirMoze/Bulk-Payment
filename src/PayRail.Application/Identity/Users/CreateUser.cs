using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Common;
using PayRail.Domain.Enums;

namespace PayRail.Application.Identity.Users;

public sealed record CreateUserCommand(string Email, string DisplayName, IReadOnlyList<UserRole> Roles, string InitialPassword);

/// <summary>An admin adds a person to their tenant with an initial password they hand over out of band.</summary>
public sealed class CreateUserHandler(
    ITenantContext tenant,
    IPermissionChecker permissions,
    IUserRepository users,
    IUserFactory userFactory,
    IPasswordHasher hasher,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider) : ICommandHandler<CreateUserCommand, UserView>
{
    public async Task<UserView> HandleAsync(CreateUserCommand command, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ManageUsers);

        var email = IdentityRules.NormalizeEmail(command.Email);
        var errors = new Dictionary<string, string[]>();
        IdentityRules.ValidateEmail(email, errors);
        IdentityRules.ValidateName(command.DisplayName, "displayName", errors);
        IdentityRules.ValidatePassword(command.InitialPassword, "initialPassword", errors);
        if (command.Roles is not { Count: > 0 })
        {
            errors["roles"] = ["At least one role is required."];
        }

        IdentityRules.ThrowIfAny(errors);

        var user = userFactory.CreatePerson(
            tenant.TenantId,
            email,
            command.DisplayName.Trim(),
            command.Roles,
            hasher.Hash(command.InitialPassword),
            timeProvider.GetUtcNow().UtcDateTime);
        users.Add(user);
        auditTrail.Record("user.created", "user", user.Id.ToString("D"), after: new { user.Email, user.DisplayName, Roles = user.Roles.Select(r => r.ToString()) });

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            // Emails are unique across tenants: don't say where the other account lives.
            throw new ConflictException("That email address is already in use.");
        }

        return UserView.From(user);
    }
}
