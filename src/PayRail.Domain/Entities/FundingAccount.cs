using PayRail.Domain.Common;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// Aggregate root holding a tenant's disbursement float. Invariants (§3.2):
/// <c>AvailableBalance &gt;= 0</c>, <c>ReservedBalance &gt;= 0</c>, every operation takes a positive
/// <see cref="Money"/> in the account currency.
/// </summary>
public sealed class FundingAccount : ITenantOwned
{
    private FundingAccount()
    {
        Currency = string.Empty;
    }

    private FundingAccount(Guid id, Guid tenantId, string currency, decimal availableBalance)
    {
        Id = id;
        TenantId = tenantId;
        Currency = currency;
        AvailableBalance = availableBalance;
    }

    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public string Currency { get; init; }

    public decimal AvailableBalance { get; private set; }

    public decimal ReservedBalance { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c> optimistic-concurrency token.</summary>
    public uint Version { get; private set; }

    public Money Available => new(AvailableBalance, Currency);

    public Money Reserved => new(ReservedBalance, Currency);

    /// <summary>
    /// Opens an account. Funding (top-ups) is a Phase 2 feature (§11.4.4); the opening balance is how
    /// v1 seeds float.
    /// </summary>
    public static FundingAccount Open(Guid id, Guid tenantId, Money openingBalance)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("Account id is required.");
        }

        if (tenantId == Guid.Empty)
        {
            throw new DomainException("Tenant id is required.");
        }

        if (openingBalance.Amount < 0m)
        {
            throw new DomainException("Opening balance cannot be negative.");
        }

        return new FundingAccount(id, tenantId, openingBalance.Currency, openingBalance.Amount);
    }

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
