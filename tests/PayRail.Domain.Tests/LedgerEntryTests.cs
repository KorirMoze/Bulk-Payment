using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class LedgerEntryTests
{
    [Fact]
    public void Captures_balances_after_the_change()
    {
        var account = new FundingAccountFactory().Open(Guid.NewGuid(), Guid.NewGuid(), new Money(500m, "KES"));
        var itemId = Guid.NewGuid();
        var amount = new Money(120m, "KES");

        FundingAccountService.ReserveFunds(account, amount);
        var entry = new LedgerEntryFactory().Record(account, LedgerEntryType.ReservationHold, amount, itemId, "hold", DateTime.UtcNow);

        Assert.Equal(380m, entry.AvailableBalanceAfter);
        Assert.Equal(120m, entry.ReservedBalanceAfter);
        Assert.Equal(account.TenantId, entry.TenantId);
        Assert.Equal(DeterministicId.ForLedgerEntry(itemId, nameof(LedgerEntryType.ReservationHold)), entry.Id);
    }

    [Fact]
    public void Entry_ids_differ_per_type_for_same_item()
    {
        var account = new FundingAccountFactory().Open(Guid.NewGuid(), Guid.NewGuid(), new Money(500m, "KES"));
        var itemId = Guid.NewGuid();
        var amount = new Money(1m, "KES");

        var hold = new LedgerEntryFactory().Record(account, LedgerEntryType.ReservationHold, amount, itemId, "h", DateTime.UtcNow);
        var settle = new LedgerEntryFactory().Record(account, LedgerEntryType.DisbursementSettlement, amount, itemId, "s", DateTime.UtcNow);

        Assert.NotEqual(hold.Id, settle.Id);
    }

    [Fact]
    public void Rejects_currency_mismatch()
    {
        var account = new FundingAccountFactory().Open(Guid.NewGuid(), Guid.NewGuid(), new Money(500m, "KES"));

        Assert.Throws<DomainException>(() =>
            new LedgerEntryFactory().Record(account, LedgerEntryType.ReservationHold, new Money(1m, "USD"), Guid.NewGuid(), "x", DateTime.UtcNow));
    }
}
