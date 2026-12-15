using PayRail.Domain.Common;
using PayRail.Domain.Enums;

namespace PayRail.Domain.Entities;

/// <summary>
/// Immutable, append-only audit record (§3.5). Exactly one entry per balance change, written in the same
/// transaction, capturing the account balances <em>after</em> the change. The id is deterministic per
/// (payout item, entry type), so the database rejects a second hold/settlement/credit for the same item.
/// Created only by <c>LedgerEntryFactory</c> (PayRail.Infrastructure/Factories).
/// </summary>
public sealed class LedgerEntry : ITenantOwned
{
    internal LedgerEntry()
    {
        Currency = string.Empty;
        Description = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public Guid AccountId { get; internal init; }

    public Guid PayoutItemId { get; internal init; }

    public LedgerEntryType EntryType { get; internal init; }

    public decimal Amount { get; internal init; }

    public string Currency { get; internal init; }

    public decimal AvailableBalanceAfter { get; internal init; }

    public decimal ReservedBalanceAfter { get; internal init; }

    public string Description { get; internal init; }

    public DateTime OccurredOnUtc { get; internal init; }
}
