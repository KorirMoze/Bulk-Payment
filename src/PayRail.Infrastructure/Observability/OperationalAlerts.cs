using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Operations;

namespace PayRail.Infrastructure.Observability;

/// <summary>Alerts surface as critical logs (routed to paging) and the <c>payrail.items.stuck_processing</c> counter.</summary>
internal sealed class OperationalAlerts(ILogger<OperationalAlerts> logger) : IOperationalAlerts
{
    public void PayoutNeedsManualReview(Guid tenantId, Guid payoutItemId, TimeSpan age, string reason)
    {
        PayRailTelemetry.StuckPayoutAlerts.Add(1);
        logger.LogCritical(
            "ALERT: payout {PayoutItemId} (tenant {TenantId}) stuck in Processing for {Age}; manual review required. {Reason}",
            payoutItemId,
            tenantId,
            age,
            reason);
    }
}
