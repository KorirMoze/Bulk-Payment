using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// Immutable, append-only audit record (§3.5). Exactly one entry per balance change, written in the same
/// transaction, capturing the account balances <em>after</em> the change. The id is deterministic per
/// (payout item, entry type), so the database rejects a second hold/settlement/credit for the same item.
/// </summary>
public sealed class LedgerEntry : ITenantOwned
{
    private LedgerEntry()
    {
        Currency = string.Empty;
        Description = string.Empty;
    }

    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public Guid AccountId { get; init; }

    public Guid PayoutItemId { get; init; }

    public LedgerEntryType EntryType { get; init; }

    public decimal Amount { get; init; }

    public string Currency { get; init; }

    public decimal AvailableBalanceAfter { get; init; }

    public decimal ReservedBalanceAfter { get; init; }

    public string Description { get; init; }

    public DateTime OccurredOnUtc { get; init; }

    /// <summary>
    /// Records a balance change that has just been applied to <paramref name="account"/>.
    /// Call it immediately after the corresponding <see cref="FundingAccount"/> method.
    /// </summary>
    public static LedgerEntry Record(
        FundingAccount account,
        LedgerEntryType entryType,
        Money amount,
        Guid payoutItemId,
        string description,
        DateTime occurredOnUtc)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (!string.Equals(amount.Currency, account.Currency, StringComparison.Ordinal))
        {
            throw new DomainException($"Currency mismatch: account is {account.Currency}, entry is {amount.Currency}.");
        }

        if (!amount.IsPositive)
        {
            throw new DomainException("Ledger entry amount must be greater than zero.");
        }

        if (payoutItemId == Guid.Empty)
        {
            throw new DomainException("Payout item id is required.");
        }

        return new LedgerEntry
        {
            Id = DeterministicId.ForLedgerEntry(payoutItemId, entryType.ToString()),
            TenantId = account.TenantId,
            AccountId = account.Id,
            PayoutItemId = payoutItemId,
            EntryType = entryType,
            Amount = amount.Amount,
            Currency = amount.Currency,
            AvailableBalanceAfter = account.AvailableBalance,
            ReservedBalanceAfter = account.ReservedBalance,
            Description = description,
            OccurredOnUtc = occurredOnUtc,
        };
    }
}
