using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("100.125", "KES", "100.13")]
    [InlineData("100.124", "KES", "100.12")]
    [InlineData("-2.345", "KES", "-2.35")]
    [InlineData("100.5", "UGX", "101")]
    [InlineData("100.49", "UGX", "100")]
    [InlineData("2500.5", "UGX", "2501")]
    [InlineData("0.005", "USD", "0.01")]
    public void Rounds_to_currency_minor_units_away_from_zero(string input, string currency, string expected)
    {
        var money = new Money(decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture), currency);

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), money.Amount);
    }

    [Fact]
    public void Normalizes_currency_to_upper_case()
    {
        Assert.Equal("KES", new Money(1m, " kes ").Currency);
    }

    [Fact]
    public void Rejects_unknown_currency()
    {
        Assert.Throws<DomainException>(() => new Money(1m, "XYZ"));
        Assert.Throws<DomainException>(() => new Money(1m, ""));
    }

    [Fact]
    public void Adds_and_subtracts_same_currency()
    {
        var a = new Money(10.10m, "KES");
        var b = new Money(0.95m, "KES");

        Assert.Equal(new Money(11.05m, "KES"), a + b);
        Assert.Equal(new Money(9.15m, "KES"), a - b);
        Assert.True(a > b);
        Assert.True(b <= a);
    }

    [Fact]
    public void Arithmetic_and_comparison_across_currencies_throw()
    {
        var kes = new Money(10m, "KES");
        var ugx = new Money(10m, "UGX");

        Assert.Throws<DomainException>(() => kes + ugx);
        Assert.Throws<DomainException>(() => kes - ugx);
        Assert.Throws<DomainException>(() => kes > ugx);
        Assert.Throws<DomainException>(() => kes.CompareTo(ugx));
    }

    [Fact]
    public void Equal_values_are_equal()
    {
        Assert.Equal(new Money(5m, "KES"), new Money(5.000m, "kes"));
        Assert.NotEqual(new Money(5m, "KES"), new Money(5m, "USD"));
    }
}
