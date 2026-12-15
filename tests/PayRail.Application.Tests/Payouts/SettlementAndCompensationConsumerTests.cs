using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PayRail.Application.Payouts;
using PayRail.Application.Tests.Fakes;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Application.Tests.Payouts;

public sealed class SettlementAndCompensationConsumerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly InMemoryStore _store = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly FundingAccount _account;
    private readonly PayoutItem _item;

    public SettlementAndCompensationConsumerTests()
    {
        var tenantId = Guid.NewGuid();
        _account = new FundingAccountFactory().Open(Guid.NewGuid(), tenantId, new Money(1_000m, "KES"));
        FundingAccountService.ReserveFunds(_account, new Money(200m, "KES"));
        _item = new PayoutItemFactory().CreatePending(tenantId, Guid.NewGuid(), _account.Id, 1, "254712345104", new Money(200m, "KES"), null, Now.UtcDateTime);
        PayoutItemStateService.MarkProcessing(_item, Now.UtcDateTime);
        _store.Accounts[_account.Id] = _account;
        _store.Items[_item.Id] = _item;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PayoutItemSucceededEvent Succeeded() =>
        new(DeterministicId.ForPayoutSucceeded(_item.Id), Guid.NewGuid(), Now.UtcDateTime, _account.TenantId, _item.Id, "MPESA-9");

    private PayoutItemFailedEvent Failed() =>
        new(DeterministicId.ForPayoutFailed(_item.Id), Guid.NewGuid(), Now.UtcDateTime, _account.TenantId, _item.Id, "INVALID_RECIPIENT", "Unknown MSISDN");

    private PayoutSettlementConsumer Settlement() => new(_store, _store, _store, new LedgerEntryFactory(), _store, _store, _time, NullLogger<PayoutSettlementConsumer>.Instance);

    private PayoutCompensationConsumer Compensation() => new(_store, _store, _store, new LedgerEntryFactory(), _store, _store, _time, NullLogger<PayoutCompensationConsumer>.Instance);

    [Fact]
    public async Task Settlement_marks_succeeded_settles_funds_and_appends_entry()
    {
        await Settlement().ConsumeAsync(Succeeded(), Ct);

        Assert.Equal(PayoutStatus.Succeeded, _item.Status);
        Assert.Equal(800m, _account.AvailableBalance);
        Assert.Equal(0m, _account.ReservedBalance);
        var entry = Assert.Single(_store.Ledger);
        Assert.Equal(LedgerEntryType.DisbursementSettlement, entry.EntryType);
    }

    [Fact]
    public async Task Compensation_marks_failed_releases_funds_and_appends_entry()
    {
        await Compensation().ConsumeAsync(Failed(), Ct);

        Assert.Equal(PayoutStatus.Failed, _item.Status);
        Assert.Equal(1_000m, _account.AvailableBalance);
        Assert.Equal(0m, _account.ReservedBalance);
        Assert.Equal(LedgerEntryType.CompensationCredit, Assert.Single(_store.Ledger).EntryType);
    }

    [Fact]
    public async Task Duplicate_events_apply_once()
    {
        await Compensation().ConsumeAsync(Failed(), Ct);
        await Compensation().ConsumeAsync(Failed(), Ct);

        Assert.Equal(1_000m, _account.AvailableBalance);
        Assert.Single(_store.Ledger);
    }

    [Fact]
    public async Task Failure_after_success_never_releases_funds()
    {
        await Settlement().ConsumeAsync(Succeeded(), Ct);

        await Assert.ThrowsAsync<PayoutStateConflictException>(() => Compensation().ConsumeAsync(Failed(), Ct));

        Assert.Equal(800m, _account.AvailableBalance);
        Assert.Equal(PayoutStatus.Succeeded, _item.Status);
    }

    [Fact]
    public async Task Success_after_compensation_is_escalated()
    {
        await Compensation().ConsumeAsync(Failed(), Ct);

        await Assert.ThrowsAsync<PayoutStateConflictException>(() => Settlement().ConsumeAsync(Succeeded(), Ct));
        Assert.Equal(PayoutStatus.Failed, _item.Status);
    }
}
