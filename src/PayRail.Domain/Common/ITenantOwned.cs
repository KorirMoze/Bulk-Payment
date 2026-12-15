namespace PayRail.Domain.Common;

/// <summary>Marks an aggregate/entity that belongs to exactly one tenant (§11.6.1).</summary>
public interface ITenantOwned
{
    Guid TenantId { get; }
}
