using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class FundingAccountTests
{
    private static FundingAccount NewAccount(decimal balance = 1_000m) =>
        new FundingAccountFactory().Open(Guid.NewGuid(), Guid.NewGuid(), new Money(balance, "KES"));

    private static Money Kes(decimal amount) => new(amount, "KES");

    [Fact]
    public void Reserve_moves_available_to_reserved()
    {
        var account = NewAccount();

        FundingAccountService.ReserveFunds(account, Kes(250.50m));

        Assert.Equal(749.50m, account.AvailableBalance);
        Assert.Equal(250.50m, account.ReservedBalance);
    }

    [Fact]
    public void Reserve_more_than_available_throws_and_changes_nothing()
    {
        var account = NewAccount(100m);

        Assert.Throws<DomainException>(() => FundingAccountService.ReserveFunds(account, Kes(100.01m)));
        Assert.Equal(100m, account.AvailableBalance);
        Assert.Equal(0m, account.ReservedBalance);
    }

    [Fact]
    public void Reserve_exact_available_is_allowed()
    {
        var account = NewAccount(100m);

        FundingAccountService.ReserveFunds(account, Kes(100m));

        Assert.Equal(0m, account.AvailableBalance);
        Assert.False(FundingAccountService.CanReserve(account, Kes(0.01m)));
    }

    [Fact]
    public void Settle_decreases_reserved_only()
    {
        var account = NewAccount();
        FundingAccountService.ReserveFunds(account, Kes(300m));

        FundingAccountService.SettleReservedFunds(account, Kes(200m));

        Assert.Equal(700m, account.AvailableBalance);
        Assert.Equal(100m, account.ReservedBalance);
    }

    [Fact]
    public void Release_moves_reserved_back_to_available()
    {
        var account = NewAccount();
        FundingAccountService.ReserveFunds(account, Kes(300m));

        FundingAccountService.ReleaseReservedFunds(account, Kes(300m));

        Assert.Equal(1_000m, account.AvailableBalance);
        Assert.Equal(0m, account.ReservedBalance);
    }

    [Fact]
    public void Settle_or_release_more_than_reserved_throws()
    {
        var account = NewAccount();
        FundingAccountService.ReserveFunds(account, Kes(50m));

        Assert.Throws<DomainException>(() => FundingAccountService.SettleReservedFunds(account, Kes(50.01m)));
        Assert.Throws<DomainException>(() => FundingAccountService.ReleaseReservedFunds(account, Kes(51m)));
        Assert.Equal(50m, account.ReservedBalance);
    }

    [Fact]
    public void Currency_mismatch_throws_on_every_operation()
    {
        var account = NewAccount();
        var usd = new Money(1m, "USD");

        Assert.Throws<DomainException>(() => FundingAccountService.ReserveFunds(account, usd));
        Assert.Throws<DomainException>(() => FundingAccountService.SettleReservedFunds(account, usd));
        Assert.Throws<DomainException>(() => FundingAccountService.ReleaseReservedFunds(account, usd));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-0.01)]
    public void Zero_and_negative_amounts_throw(decimal amount)
    {
        var account = NewAccount();
        FundingAccountService.ReserveFunds(account, Kes(10m));

        Assert.Throws<DomainException>(() => FundingAccountService.ReserveFunds(account, Kes(amount)));
        Assert.Throws<DomainException>(() => FundingAccountService.SettleReservedFunds(account, Kes(amount)));
        Assert.Throws<DomainException>(() => FundingAccountService.ReleaseReservedFunds(account, Kes(amount)));
    }

    [Fact]
    public void Opening_with_negative_balance_throws()
    {
        Assert.Throws<DomainException>(() => new FundingAccountFactory().Open(Guid.NewGuid(), Guid.NewGuid(), Kes(-1m)));
    }
}
