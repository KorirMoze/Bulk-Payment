using System.Text.Json;
using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;

namespace PayRail.Infrastructure.Factories;

/// <summary>
/// Serializes the before/after snapshots to JSON (camelCase) for the <c>jsonb</c> columns. The id needs no
/// <c>DeterministicId</c>: the row commits only with the action it records.
/// </summary>
public sealed class AuditLogFactory : IAuditLogFactory
{
    private const int MaxActorNameLength = 100;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public AuditLogEntry Record(
        Guid tenantId,
        Guid? actorId,
        string actorName,
        string action,
        string targetType,
        string targetId,
        object? before,
        object? after,
        string? ipAddress,
        DateTime occurredOnUtc)
    {
        if (tenantId == Guid.Empty)
        {
            throw new DomainException("Tenant id is required.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetType);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetId);

        var actor = string.IsNullOrWhiteSpace(actorName) ? "unknown" : actorName.Trim();
        return new AuditLogEntry
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(DateTime.SpecifyKind(occurredOnUtc, DateTimeKind.Utc))),
            TenantId = tenantId,
            ActorId = actorId,
            ActorName = actor.Length > MaxActorNameLength ? actor[..MaxActorNameLength] : actor,
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Before = before is null ? null : JsonSerializer.Serialize(before, Json),
            After = after is null ? null : JsonSerializer.Serialize(after, Json),
            IpAddress = ipAddress,
            OccurredOnUtc = occurredOnUtc,
        };
    }
}
