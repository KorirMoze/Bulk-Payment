namespace PayRail.Domain.Enums;

/// <summary>
/// What a person (or an API key's service account) may do in their tenant (§11.6.2). A user can hold several roles.
/// Stored by name, so the numbers are never persisted.
/// </summary>
public enum UserRole
{
    /// <summary>Creates batches and runs previews.</summary>
    Uploader,

    /// <summary>Approves or rejects batches (maker-checker).</summary>
    Approver,

    /// <summary>Reviews sanctions-screening holds.</summary>
    Compliance,

    /// <summary>Read only.</summary>
    Viewer,

    /// <summary>Manages users, API keys, limits, schedules and webhooks.</summary>
    Admin,
}
