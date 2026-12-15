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

/// <summary>Scoped, settable tenant context. Set exactly once per scope.</summary>
public sealed class TenantContext : ITenantContext
{
    private Guid _tenantId;
    private bool _isSystem;
    private bool _isSet;

    public Guid TenantId => _tenantId;

    public bool IsSystem => _isSystem;

    public bool HasTenant => _isSet && !_isSystem && _tenantId != Guid.Empty;

    public void SetTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("Tenant id is required.", nameof(tenantId));
        }

        EnsureNotSet();
        _tenantId = tenantId;
        _isSet = true;
    }

    public void UseSystemScope()
    {
        EnsureNotSet();
        _isSystem = true;
        _isSet = true;
    }

    private void EnsureNotSet()
    {
        if (_isSet)
        {
            throw new InvalidOperationException("The tenant context has already been set for this scope.");
        }
    }
}
