using PayRail.Application.Common;
using PayRail.Application.Identity;
using PayRail.Application.Identity.ApiKeys;
using PayRail.Application.Identity.Users;
using PayRail.Domain.Enums;

namespace PayRail.Api.Contracts.Identity;

internal static class IdentityMappings
{
    public static SignInCommand ToCommand(this SignInRequest request) => new(request.Email ?? string.Empty, request.Password ?? string.Empty);

    public static ChangePasswordCommand ToCommand(this ChangePasswordRequest request) =>
        new(request.CurrentPassword ?? string.Empty, request.NewPassword ?? string.Empty);

    public static CreateUserCommand ToCommand(this CreateUserRequest request) =>
        new(request.Email ?? string.Empty, request.DisplayName ?? string.Empty, ParseRoles(request.Roles), request.InitialPassword ?? string.Empty);

    public static UpdateUserRolesCommand ToCommand(this UpdateUserRolesRequest request, Guid userId) => new(userId, ParseRoles(request.Roles));

    public static CreateApiKeyCommand ToCommand(this CreateApiKeyRequest request) => new(request.Name ?? string.Empty, ParseRoles(request.Roles));

    public static UserResponse ToResponse(this UserView view) => new(
        view.Id,
        view.Email,
        view.DisplayName,
        view.Roles.Select(r => r.ToString()).ToList(),
        view.Active,
        view.LockedUntilUtc,
        view.LastSignInOnUtc,
        view.CreatedOnUtc);

    public static IReadOnlyList<UserResponse> ToResponse(this IReadOnlyList<UserView> views) => views.Select(v => v.ToResponse()).ToList();

    public static SignInResponse ToResponse(this SignedIn result) =>
        new(result.AccessToken.Token, "Bearer", result.AccessToken.ExpiresOnUtc, result.User.ToResponse());

    public static CurrentUserResponse ToResponse(this CurrentUserView view) => new(
        view.TenantId,
        view.UserId,
        view.Name,
        view.Email,
        view.Roles.Select(r => r.ToString()).ToList(),
        view.Permissions.Select(p => p.ToString()).ToList());

    public static ApiKeyResponse ToResponse(this ApiKeyView view) =>
        new(view.Id, view.Name, view.KeyPrefix, view.Roles.Select(r => r.ToString()).ToList(), view.CreatedOnUtc, view.RevokedOnUtc);

    public static IReadOnlyList<ApiKeyResponse> ToResponse(this IReadOnlyList<ApiKeyView> views) => views.Select(v => v.ToResponse()).ToList();

    public static CreatedApiKeyResponse ToResponse(this CreatedApiKey created) => new(created.Secret, created.Key.ToResponse());

    /// <summary>Role names, case-insensitive. Unknown names are a 400, not silently dropped.</summary>
    private static List<UserRole> ParseRoles(IReadOnlyList<string>? names)
    {
        var roles = new List<UserRole>();
        foreach (var name in names ?? [])
        {
            if (!Enum.TryParse<UserRole>(name, ignoreCase: true, out var role) || !Enum.IsDefined(role) || int.TryParse(name, out _))
            {
                throw new RequestValidationException("roles", $"Unknown role '{name}'. Use: {string.Join(", ", Enum.GetNames<UserRole>())}.");
            }

            roles.Add(role);
        }

        return roles;
    }
}
