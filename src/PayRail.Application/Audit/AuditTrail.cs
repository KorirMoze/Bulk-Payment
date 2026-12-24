using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;

namespace PayRail.Application.Audit;

public sealed class AuditTrail(
    ITenantContext tenant,
    ICurrentUser currentUser,
    IAuditLogFactory factory,
    IAuditLogRepository entries,
    TimeProvider timeProvider) : IAuditTrail
{
    public void Record(string action, string targetType, string targetId, object? before = null, object? after = null)
    {
        if (!tenant.HasTenant)
        {
            throw new InvalidOperationException("An audit entry needs a tenant scope.");
        }

        entries.Add(factory.Record(
            tenant.TenantId,
            currentUser.UserId,
            currentUser.Name,
            action,
            targetType,
            targetId,
            before,
            after,
            currentUser.IpAddress,
            timeProvider.GetUtcNow().UtcDateTime));
    }
}
