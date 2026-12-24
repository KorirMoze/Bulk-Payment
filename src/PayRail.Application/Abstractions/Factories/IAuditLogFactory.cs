using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>Creates audit entries. Implemented by <c>AuditLogFactory</c> in PayRail.Infrastructure.</summary>
public interface IAuditLogFactory
{
    AuditLogEntry Record(
        Guid tenantId,
        Guid? actorId,
        string actorName,
        string action,
        string targetType,
        string targetId,
        object? before,
        object? after,
        string? ipAddress,
        DateTime occurredOnUtc);
}
