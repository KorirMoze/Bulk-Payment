using System.Collections.Frozen;
using PayRail.Domain.Enums;

namespace PayRail.Application.Identity;

/// <summary>
/// The one table of which role may do what (§11.6.2). Every role can read payouts. Admin manages people and keys but
/// does not approve or upload unless the user also holds those roles, so an admin cannot bypass maker-checker alone.
/// </summary>
public static class RolePermissions
{
    private static readonly FrozenDictionary<UserRole, Permission[]> Grants = new Dictionary<UserRole, Permission[]>
    {
        [UserRole.Uploader] = [Permission.ViewPayouts, Permission.CreateBatches],
        [UserRole.Approver] = [Permission.ViewPayouts, Permission.ApproveBatches],
        [UserRole.Compliance] = [Permission.ViewPayouts, Permission.ReviewScreening],
        [UserRole.Viewer] = [Permission.ViewPayouts],
        [UserRole.Admin] = [Permission.ViewPayouts, Permission.ManageUsers, Permission.ManageApiKeys],
    }.ToFrozenDictionary();

    public static IReadOnlySet<Permission> For(IEnumerable<UserRole> roles) =>
        roles.SelectMany(r => Grants.TryGetValue(r, out var granted) ? granted : []).ToHashSet();
}
