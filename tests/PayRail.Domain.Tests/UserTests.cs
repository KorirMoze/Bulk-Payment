using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class UserTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);

    private static User Person(params UserRole[] roles) =>
        new UserFactory().CreatePerson(Guid.NewGuid(), "  Jane.Doe@Example.COM ", "Jane Doe", roles.Length == 0 ? [UserRole.Uploader] : roles, "hash", Now);

    [Fact]
    public void A_person_is_created_active_with_a_normalized_email_and_sorted_distinct_roles()
    {
        var user = Person(UserRole.Viewer, UserRole.Uploader, UserRole.Viewer);

        Assert.Equal("jane.doe@example.com", user.Email);
        Assert.True(user.Active);
        Assert.False(user.IsServiceAccount);
        Assert.Equal([UserRole.Uploader, UserRole.Viewer], user.Roles);
        Assert.Equal(7, user.Id.Version);
    }

    [Fact]
    public void A_user_needs_at_least_one_role()
    {
        Assert.Throws<DomainException>(() => new UserFactory().CreatePerson(Guid.NewGuid(), "a@b.co", "A", [], "hash", Now));
        var user = Person();
        Assert.Throws<DomainException>(() => UserStateService.AssignRoles(user, []));
    }

    [Fact]
    public void A_service_account_has_no_email_or_password_and_cannot_sign_in()
    {
        var account = new UserFactory().CreateServiceAccount(Guid.NewGuid(), "payroll-export", [UserRole.Uploader], Now);

        Assert.Null(account.Email);
        Assert.Null(account.PasswordHash);
        Assert.False(UserStateService.CanSignIn(account, Now));
        Assert.Throws<DomainException>(() => UserStateService.SetPasswordHash(account, "hash"));
    }

    [Fact]
    public void Five_wrong_passwords_lock_the_account_for_fifteen_minutes()
    {
        var user = Person();

        for (var attempt = 1; attempt < UserStateService.MaxFailedSignIns; attempt++)
        {
            Assert.False(UserStateService.RecordFailedSignIn(user, Now));
            Assert.True(UserStateService.CanSignIn(user, Now));
        }

        Assert.True(UserStateService.RecordFailedSignIn(user, Now));
        Assert.False(UserStateService.CanSignIn(user, Now));
        Assert.False(UserStateService.CanSignIn(user, Now.AddMinutes(14)));
        Assert.True(UserStateService.CanSignIn(user, Now + UserStateService.LockoutDuration));
    }

    [Fact]
    public void A_successful_sign_in_resets_the_failure_count()
    {
        var user = Person();
        UserStateService.RecordFailedSignIn(user, Now);
        UserStateService.RecordFailedSignIn(user, Now);

        UserStateService.RecordSuccessfulSignIn(user, Now);

        Assert.Equal(0, user.FailedSignInCount);
        Assert.Equal(Now, user.LastSignInOnUtc);
    }

    [Fact]
    public void A_deactivated_user_cannot_sign_in_until_reactivated()
    {
        var user = Person();

        UserStateService.Deactivate(user);
        Assert.False(UserStateService.CanSignIn(user, Now));
        Assert.Throws<DomainException>(() => UserStateService.Deactivate(user));
        Assert.Throws<DomainException>(() => UserStateService.RecordSuccessfulSignIn(user, Now));

        UserStateService.Reactivate(user);
        Assert.True(UserStateService.CanSignIn(user, Now));
        Assert.Throws<DomainException>(() => UserStateService.Reactivate(user));
    }

    [Fact]
    public void Reactivating_clears_a_lockout()
    {
        var user = Person();
        for (var i = 0; i < UserStateService.MaxFailedSignIns; i++)
        {
            UserStateService.RecordFailedSignIn(user, Now);
        }

        UserStateService.Deactivate(user);
        UserStateService.Reactivate(user);

        Assert.Null(user.LockedUntilUtc);
        Assert.True(UserStateService.CanSignIn(user, Now));
    }
}
