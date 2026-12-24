using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Application.Identity.Users;
using PayRail.Domain.Services;

namespace PayRail.Application.Identity;

public sealed record ChangePasswordCommand(string CurrentPassword, string NewPassword);

/// <summary>A signed-in person changes their own password; the current one must be given.</summary>
public sealed class ChangePasswordHandler(
    ICurrentUser currentUser,
    IUserRepository users,
    IPasswordHasher hasher,
    IAuditTrail auditTrail,
    IUnitOfWork unitOfWork) : ICommandHandler<ChangePasswordCommand, UserView>
{
    public async Task<UserView> HandleAsync(ChangePasswordCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new AuthenticationFailedException("Sign in as a person to change a password.");
        }

        var errors = new Dictionary<string, string[]>();
        IdentityRules.ValidatePassword(command.NewPassword, "newPassword", errors);
        IdentityRules.ThrowIfAny(errors);

        var user = await users.GetAsync(userId, cancellationToken) ?? throw new NotFoundException("User", userId);
        if (user.PasswordHash is null || hasher.Verify(user.PasswordHash, command.CurrentPassword ?? string.Empty) == PasswordVerification.Failed)
        {
            throw new RequestValidationException("currentPassword", "The current password is incorrect.");
        }

        UserStateService.SetPasswordHash(user, hasher.Hash(command.NewPassword));
        auditTrail.Record("user.password_changed", "user", user.Id.ToString("D"));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return UserView.From(user);
    }
}
