using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Infrastructure.Factories;

public sealed class LedgerEntryFactory : ILedgerEntryFactory
{
    public LedgerEntry Record(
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
