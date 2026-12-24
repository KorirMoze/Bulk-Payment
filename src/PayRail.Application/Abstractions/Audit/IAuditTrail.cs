namespace PayRail.Application.Abstractions.Audit;

/// <summary>
/// Stages an <c>audit_log</c> row for the current user and tenant (§11.6.2). Call it next to the change it records,
/// before <c>SaveChangesAsync</c>, so both commit in the same transaction. <paramref name="before"/> and
/// <paramref name="after"/> are small anonymous objects, serialized to JSON; never pass secrets.
/// </summary>
public interface IAuditTrail
{
    void Record(string action, string targetType, string targetId, object? before = null, object? after = null);
}
