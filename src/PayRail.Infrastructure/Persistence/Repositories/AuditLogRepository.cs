using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Entities;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class AuditLogRepository(PayRailDbContext db) : IAuditLogRepository
{
    public void Add(AuditLogEntry entry) => db.AuditLog.Add(entry);
}
