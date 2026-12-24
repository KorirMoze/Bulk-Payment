using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Common;
using PayRail.Application.Identity.Users;
using PayRail.Domain.Services;

namespace PayRail.Application.Identity;

public sealed record SignInCommand(string Email, string Password);

public sealed record SignedIn(AccessToken AccessToken, UserView User);

/// <summary>
/// Email + password sign-in. It runs before the tenant is known, so the edge puts this one request in system scope
/// and the handler refuses to run anywhere else. Every failure gives the same message, and an unknown email still
/// costs one hash check, so responses don't reveal which emails exist. Five wrong passwords lock the account for
/// 15 minutes (<see cref="UserStateService"/>).
/// </summary>
public sealed class SignInHandler(
    ITenantContext tenant,
    ICurrentUser currentUser,
    IUserRepository users,
    IPasswordHasher hasher,
    IAccessTokenIssuer tokens,
    IAuditLogFactory auditFactory,
    IAuditLogRepository audit,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<SignInHandler> logger) : ICommandHandler<SignInCommand, SignedIn>
{
    public const string FailureMessage = "Email or password is incorrect, or the account is locked or deactivated.";

    private static string? _timingHash;

    public async Task<SignedIn> HandleAsync(SignInCommand command, CancellationToken cancellationToken)
    {
        if (!tenant.IsSystem)
        {
            throw new InvalidOperationException("Sign-in must run in the edge's system scope.");
        }

        var email = IdentityRules.NormalizeEmail(command.Email);
        var password = command.Password ?? string.Empty;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = email.Length == 0 ? null : await users.FindByEmailAsync(email, cancellationToken);

        if (user is null || !UserStateService.CanSignIn(user, now))
        {
            // Same cost as a real check, so timing doesn't reveal whether the account exists.
            _ = hasher.Verify(_timingHash ??= hasher.Hash(Guid.NewGuid().ToString()), password);
            logger.LogInformation("Sign-in refused: unknown, locked or deactivated account");
            throw new AuthenticationFailedException(FailureMessage);
        }

        var verification = hasher.Verify(user.PasswordHash!, password);
        if (verification == PasswordVerification.Failed)
        {
            var locked = UserStateService.RecordFailedSignIn(user, now);
            Audit(user, locked ? "user.locked_out" : "user.sign_in_failed", now);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            if (locked)
            {
                logger.LogWarning("Wrong password for user {UserId}; account locked for {Minutes} minutes", user.Id, UserStateService.LockoutDuration.TotalMinutes);
            }
            else
            {
                logger.LogInformation("Wrong password for user {UserId}", user.Id);
            }

            throw new AuthenticationFailedException(FailureMessage);
        }

        UserStateService.RecordSuccessfulSignIn(user, now);
        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            UserStateService.SetPasswordHash(user, hasher.Hash(password));
        }

        Audit(user, "user.signed_in", now);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        logger.LogInformation("User {UserId} signed in", user.Id);
        return new SignedIn(tokens.Issue(user), UserView.From(user));
    }

    private void Audit(Domain.Entities.User user, string action, DateTime now) =>
        audit.Add(auditFactory.Record(user.TenantId, user.Id, user.DisplayName, action, "user", user.Id.ToString("D"), null, null, currentUser.IpAddress, now));
}
