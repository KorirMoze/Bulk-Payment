namespace PayRail.Application.Abstractions.Tenancy;

/// <summary>
/// The tenant the current scope acts for (§11.6.1). Resolved from the API key at the edge, or from
/// <c>TenantId</c> on a consumed event. System scope (cross-tenant background workers) bypasses tenant
/// filters and must only ever be entered by trusted infrastructure code.
/// </summary>
public interface ITenantContext
{
    Guid TenantId { get; }

    bool IsSystem { get; }

    bool HasTenant { get; }
}
