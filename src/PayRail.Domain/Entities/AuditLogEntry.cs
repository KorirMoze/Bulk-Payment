using PayRail.Domain.Common;

namespace PayRail.Domain.Entities;

/// <summary>
/// Append-only record of who did what (§11.6.2), written in the same transaction as the action it records. Rows are
/// never updated or deleted (a database trigger enforces it). Created only by <c>AuditLogFactory</c>.
/// </summary>
public sealed class AuditLogEntry : ITenantOwned
{
    internal AuditLogEntry()
    {
        ActorName = string.Empty;
        Action = string.Empty;
        TargetType = string.Empty;
        TargetId = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    /// <summary>The user who acted; <c>null</c> for a configured API key or the system.</summary>
    public Guid? ActorId { get; internal init; }

    /// <summary>Display name or key name at the time, kept so the entry still reads well if the user changes.</summary>
    public string ActorName { get; internal init; }

    /// <summary>Dotted verb, e.g. <c>user.created</c>, <c>user.roles_changed</c>, <c>api_key.revoked</c>.</summary>
    public string Action { get; internal init; }

    public string TargetType { get; internal init; }

    public string TargetId { get; internal init; }

    /// <summary>JSON snapshot before the change, or <c>null</c>.</summary>
    public string? Before { get; internal init; }

    /// <summary>JSON snapshot after the change, or <c>null</c>.</summary>
    public string? After { get; internal init; }

    public string? IpAddress { get; internal init; }

    public DateTime OccurredOnUtc { get; internal init; }
}
