using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>Records ledger entries (§3.5). Implemented by <c>LedgerEntryFactory</c> in PayRail.Infrastructure.</summary>
public interface ILedgerEntryFactory
{
    /// <summary>
    /// Records a balance change that has just been applied to <paramref name="account"/>.
    /// Call it immediately after the corresponding <see cref="FundingAccount"/> method.
    /// </summary>
    LedgerEntry Record(
        FundingAccount account,
        LedgerEntryType entryType,
        Money amount,
        Guid payoutItemId,
        string description,
        DateTime occurredOnUtc);
}
