namespace PayRail.Api.Contracts.Identity;

public sealed record SignInRequest(string? Email, string? Password);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

/// <summary>Roles by name: Uploader, Approver, Compliance, Viewer, Admin.</summary>
public sealed record CreateUserRequest(string? Email, string? DisplayName, IReadOnlyList<string>? Roles, string? InitialPassword);

public sealed record UpdateUserRolesRequest(IReadOnlyList<string>? Roles);

/// <summary>API keys may hold Uploader, Viewer or Compliance.</summary>
public sealed record CreateApiKeyRequest(string? Name, IReadOnlyList<string>? Roles);
