namespace PayRail.Application.Abstractions.Operations;

/// <summary>Raises alerts that need a human (paging, dashboards). Implemented in Infrastructure.</summary>
public interface IOperationalAlerts
{
    void PayoutNeedsManualReview(Guid tenantId, Guid payoutItemId, TimeSpan age, string reason);
}
