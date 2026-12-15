using PayRail.Application.Abstractions.Tenancy;

namespace PayRail.Application.Tenancy;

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
