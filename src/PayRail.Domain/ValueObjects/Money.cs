using System.Globalization;
using PayRail.Domain.Common;
using PayRail.Domain.Exceptions;

namespace PayRail.Domain.ValueObjects;

/// <summary>
/// Immutable monetary amount. The amount is always rounded to the currency's minor units
/// (<see cref="CurrencyRegistry"/>) with <see cref="MidpointRounding.AwayFromZero"/>.
/// Arithmetic and comparison across currencies throw <see cref="DomainException"/>.
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    public Money(decimal amount, string currency)
    {
        Currency = CurrencyRegistry.Normalize(currency);
        Amount = decimal.Round(amount, CurrencyRegistry.GetMinorUnits(Currency), MidpointRounding.AwayFromZero);
    }

    public decimal Amount { get; }

    public string Currency { get; }

    public bool IsPositive => Amount > 0m;

    public bool IsZero => Amount == 0m;

    public static Money Zero(string currency) => new(0m, currency);

    public static Money operator +(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount + right.Amount, left.Currency);
    }

    public static Money operator -(Money left, Money right)
    {
        EnsureSameCurrency(left, right);
        return new Money(left.Amount - right.Amount, left.Currency);
    }

    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;

    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;

    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;

    public static Money Add(Money left, Money right) => left + right;

    public static Money Subtract(Money left, Money right) => left - right;

    public int CompareTo(Money other)
    {
        EnsureSameCurrency(this, other);
        return Amount.CompareTo(other.Amount);
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Currency} {Amount.ToString("N" + CurrencyRegistry.GetMinorUnits(Currency), CultureInfo.InvariantCulture)}");

    internal static void EnsureSameCurrency(Money left, Money right)
    {
        if (!string.Equals(left.Currency, right.Currency, StringComparison.Ordinal))
        {
            throw new DomainException($"Currency mismatch: {left.Currency} vs {right.Currency}.");
        }
    }
}
