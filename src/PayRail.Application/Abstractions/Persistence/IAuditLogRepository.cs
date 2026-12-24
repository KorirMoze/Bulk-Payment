using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

/// <summary>Append-only: rows are added, never changed.</summary>
public interface IAuditLogRepository
{
    void Add(AuditLogEntry entry);
}
