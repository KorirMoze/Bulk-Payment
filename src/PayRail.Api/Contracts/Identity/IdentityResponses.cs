namespace PayRail.Api.Contracts.Identity;

public sealed record UserResponse(
    Guid Id,
    string? Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    bool Active,
    DateTime? LockedUntilUtc,
    DateTime? LastSignInOnUtc,
    DateTime CreatedOnUtc);

public sealed record SignInResponse(string AccessToken, string TokenType, DateTime ExpiresOnUtc, UserResponse User);

/// <summary><c>Permissions</c> tells the web app which actions to show; the API still checks every request.</summary>
public sealed record CurrentUserResponse(Guid TenantId, Guid? UserId, string Name, string? Email, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

public sealed record ApiKeyResponse(Guid Id, string Name, string KeyPrefix, IReadOnlyList<string> Roles, DateTime CreatedOnUtc, DateTime? RevokedOnUtc);

/// <summary><c>Key</c> is shown only in this response. Store it now; PayRail keeps only its hash.</summary>
public sealed record CreatedApiKeyResponse(string Key, ApiKeyResponse ApiKey);
