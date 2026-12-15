using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Services;

/// <summary>
/// The balance rules for a <see cref="FundingAccount"/> (§3.2). Every operation takes a positive <see cref="Money"/>
/// in the account currency, and neither balance may go below zero.
/// <code>
/// ReserveFunds         available → reserved     (ingestion)
/// SettleReservedFunds  reserved  → gone         (payout succeeded)
/// ReleaseReservedFunds reserved  → available    (payout failed: compensation)
/// </code>
/// </summary>
public static class FundingAccountService
{
    public static bool CanReserve(FundingAccount account, Money amount)
    {
        EnsureValid(account, amount);
        return account.AvailableBalance >= amount.Amount;
    }

    /// <summary>Moves <paramref name="amount"/> from available to reserved.</summary>
    public static void ReserveFunds(FundingAccount account, Money amount)
    {
        EnsureValid(account, amount);
        if (account.AvailableBalance < amount.Amount)
        {
            throw new DomainException($"Insufficient available balance to reserve {amount}.");
        }

        account.AvailableBalance -= amount.Amount;
        account.ReservedBalance += amount.Amount;
    }

    /// <summary>Decreases reserved: the money has left the system.</summary>
    public static void SettleReservedFunds(FundingAccount account, Money amount)
    {
        EnsureValid(account, amount);
        EnsureReserved(account, amount);
        account.ReservedBalance -= amount.Amount;
    }

    /// <summary>Compensation: moves <paramref name="amount"/> from reserved back to available.</summary>
    public static void ReleaseReservedFunds(FundingAccount account, Money amount)
    {
        EnsureValid(account, amount);
        EnsureReserved(account, amount);
        account.ReservedBalance -= amount.Amount;
        account.AvailableBalance += amount.Amount;
    }

    private static void EnsureReserved(FundingAccount account, Money amount)
    {
        if (account.ReservedBalance < amount.Amount)
        {
            throw new DomainException($"Reserved balance is lower than {amount}.");
        }
    }

    private static void EnsureValid(FundingAccount account, Money amount)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (!string.Equals(amount.Currency, account.Currency, StringComparison.Ordinal))
        {
            throw new DomainException($"Currency mismatch: account is {account.Currency}, amount is {amount.Currency}.");
        }

        if (!amount.IsPositive)
        {
            throw new DomainException("Amount must be greater than zero.");
        }
    }
}
