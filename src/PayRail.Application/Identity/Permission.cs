namespace PayRail.Application.Identity;

/// <summary>What a handler asks for. Roles grant permissions through <see cref="RolePermissions"/>.</summary>
public enum Permission
{
    ViewPayouts,
    CreateBatches,
    ApproveBatches,
    ReviewScreening,
    ManageUsers,
    ManageApiKeys,
}
