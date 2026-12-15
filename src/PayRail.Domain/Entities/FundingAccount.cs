using PayRail.Domain.Common;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// Aggregate root holding a tenant's disbursement float. Invariants (§3.2):
/// <c>AvailableBalance &gt;= 0</c>, <c>ReservedBalance &gt;= 0</c>, every operation takes a positive
/// <see cref="Money"/> in the account currency. Opened only by <c>FundingAccountFactory</c>
/// (PayRail.Infrastructure/Factories).
/// </summary>
public sealed class FundingAccount : ITenantOwned
{
    internal FundingAccount()
    {
        Currency = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public string Currency { get; internal init; }

    public decimal AvailableBalance { get; internal set; }

    public decimal ReservedBalance { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c> optimistic-concurrency token.</summary>
    public uint Version { get; private set; }

    public Money Available => new(AvailableBalance, Currency);

    public Money Reserved => new(ReservedBalance, Currency);

    public bool CanReserve(Money amount)
    {
        EnsureValid(amount);
        return AvailableBalance >= amount.Amount;
    }

    /// <summary>Moves <paramref name="amount"/> from available to reserved.</summary>
    public void ReserveFunds(Money amount)
    {
        EnsureValid(amount);
        if (AvailableBalance < amount.Amount)
        {
            throw new DomainException($"Insufficient available balance to reserve {amount}.");
        }

        AvailableBalance -= amount.Amount;
        ReservedBalance += amount.Amount;
    }

    /// <summary>Decreases reserved: the money has left the system.</summary>
    public void SettleReservedFunds(Money amount)
    {
        EnsureValid(amount);
        EnsureReserved(amount);
        ReservedBalance -= amount.Amount;
    }

    /// <summary>Compensation: moves <paramref name="amount"/> from reserved back to available.</summary>
    public void ReleaseReservedFunds(Money amount)
    {
        EnsureValid(amount);
        EnsureReserved(amount);
        ReservedBalance -= amount.Amount;
        AvailableBalance += amount.Amount;
    }

    private void EnsureReserved(Money amount)
    {
        if (ReservedBalance < amount.Amount)
        {
            throw new DomainException($"Reserved balance is lower than {amount}.");
        }
    }

    private void EnsureValid(Money amount)
    {
        if (!string.Equals(amount.Currency, Currency, StringComparison.Ordinal))
        {
            throw new DomainException($"Currency mismatch: account is {Currency}, amount is {amount.Currency}.");
        }

        if (!amount.IsPositive)
        {
            throw new DomainException("Amount must be greater than zero.");
        }
    }
}
