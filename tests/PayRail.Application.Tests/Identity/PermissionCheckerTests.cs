using PayRail.Application.Common;
using PayRail.Application.Identity;
using PayRail.Domain.Enums;

namespace PayRail.Application.Tests.Identity;

public sealed class PermissionCheckerTests
{
    private static PermissionChecker For(params UserRole[] roles)
    {
        var user = new CurrentUser();
        user.Set(Guid.NewGuid(), "someone", roles.ToHashSet(), ipAddress: null);
        return new PermissionChecker(user);
    }

    [Theory]
    [InlineData(UserRole.Uploader, Permission.CreateBatches)]
    [InlineData(UserRole.Approver, Permission.ApproveBatches)]
    [InlineData(UserRole.Compliance, Permission.ReviewScreening)]
    [InlineData(UserRole.Admin, Permission.ManageUsers)]
    [InlineData(UserRole.Admin, Permission.ManageApiKeys)]
    public void Each_role_grants_its_own_permission(UserRole role, Permission permission) =>
        Assert.True(For(role).Has(permission));

    [Fact]
    public void Every_role_can_view_payouts()
    {
        foreach (var role in Enum.GetValues<UserRole>())
        {
            Assert.True(For(role).Has(Permission.ViewPayouts), role.ToString());
        }
    }

    [Fact]
    public void Admin_alone_cannot_upload_or_approve()
    {
        var admin = For(UserRole.Admin);

        Assert.False(admin.Has(Permission.CreateBatches));
        Assert.False(admin.Has(Permission.ApproveBatches));
        Assert.Throws<ForbiddenException>(() => admin.Demand(Permission.ApproveBatches));
    }

    [Fact]
    public void Roles_combine()
    {
        var checker = For(UserRole.Uploader, UserRole.Approver);

        Assert.True(checker.Has(Permission.CreateBatches));
        Assert.True(checker.Has(Permission.ApproveBatches));
    }

    [Fact]
    public void An_anonymous_caller_gets_401_not_403()
    {
        var checker = new PermissionChecker(new CurrentUser());

        Assert.False(checker.Has(Permission.ViewPayouts));
        Assert.Throws<AuthenticationFailedException>(() => checker.Demand(Permission.ViewPayouts));
    }

    [Fact]
    public void The_current_user_is_set_once_per_scope()
    {
        var user = new CurrentUser();
        user.Set(null, "key", new HashSet<UserRole> { UserRole.Viewer }, null);

        Assert.Throws<InvalidOperationException>(() => user.Set(null, "again", new HashSet<UserRole>(), null));
    }
}
