using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PayRail.Application.Abstractions.Providers;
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

public sealed class PayoutDisbursementConsumerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly InMemoryStore _store = new();
    private readonly FakeProvider _provider = new();
    private readonly FakeTimeProvider _time = new(Now);
    private readonly PayoutItem _item;
    private readonly PayoutItemRequestedEvent _event;

    public PayoutDisbursementConsumerTests()
    {
        var tenantId = Guid.NewGuid();
        var batchId = Guid.NewGuid();
        _item = new PayoutItemFactory().CreatePending(tenantId, batchId, Guid.NewGuid(), 1, "254712345104", new Money(150m, "KES"), "INV-1", Now.UtcDateTime);
        _store.Items[_item.Id] = _item;
        _event = new PayoutItemRequestedEvent(DeterministicId.ForPayoutRequested(batchId, 1), Guid.NewGuid(), Now.UtcDateTime, tenantId, _item.Id, batchId, _item.AccountId, 150m, "KES");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PayoutDisbursementConsumer Consumer() =>
        new(_store, _store, _store, _store, _provider, _time, NullLogger<PayoutDisbursementConsumer>.Instance);

    [Fact]
    public async Task Marks_processing_before_calling_provider_with_item_id_as_idempotency_key()
    {
        PayoutStatus? statusDuringCall = null;
        _provider.Respond = r =>
        {
            statusDuringCall = _store.Items[r.PayoutItemId].Status;
            return DisbursementResult.Settled("MPESA-1");
        };

        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Equal(PayoutStatus.Processing, statusDuringCall);
        var request = Assert.Single(_provider.Requests);
        Assert.Equal(_item.Id, request.PayoutItemId);
        Assert.Equal(new Money(150m, "KES"), request.Amount);
    }

    [Fact]
    public async Task Settled_stages_succeeded_event()
    {
        _provider.Respond = _ => DisbursementResult.Settled("MPESA-1");

        await Consumer().ConsumeAsync(_event, Ct);

        var succeeded = Assert.IsType<PayoutItemSucceededEvent>(Assert.Single(_store.Outbox));
        Assert.Equal(DeterministicId.ForPayoutSucceeded(_item.Id), succeeded.EventId);
        Assert.Equal("MPESA-1", succeeded.ProviderReference);
        Assert.Equal(_event.CorrelationId, succeeded.CorrelationId);
        Assert.Equal(_event.TenantId, succeeded.TenantId);
        Assert.Equal(PayoutStatus.Processing, _item.Status);
    }

    [Fact]
    public async Task Accepted_stages_nothing_and_records_provider_reference()
    {
        _provider.Respond = _ => DisbursementResult.Accepted("MPESA-ASYNC");

        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Empty(_store.Outbox);
        Assert.Equal(PayoutStatus.Processing, _item.Status);
        Assert.Equal("MPESA-ASYNC", _item.ProviderReference);
    }

    [Fact]
    public async Task Terminal_rejection_stages_failed_event()
    {
        _provider.Respond = _ => DisbursementResult.Rejected("INVALID_RECIPIENT", "Unknown MSISDN");

        await Consumer().ConsumeAsync(_event, Ct);

        var failed = Assert.IsType<PayoutItemFailedEvent>(Assert.Single(_store.Outbox));
        Assert.Equal(DeterministicId.ForPayoutFailed(_item.Id), failed.EventId);
        Assert.Equal("INVALID_RECIPIENT", failed.FailureCode);
    }

    [Fact]
    public async Task Unknown_outcome_never_stages_a_failed_event()
    {
        _provider.Respond = _ => DisbursementResult.Unknown("timeout after send");

        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Empty(_store.Outbox);
        Assert.DoesNotContain(_store.Outbox, e => e is PayoutItemFailedEvent);
        Assert.Equal(PayoutStatus.Processing, _item.Status);
    }

    [Fact]
    public async Task Provider_exception_is_treated_as_unknown()
    {
        _provider.Respond = _ => throw new HttpRequestException("connection reset");

        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Empty(_store.Outbox);
        Assert.Equal(PayoutStatus.Processing, _item.Status);
    }

    [Fact]
    public async Task Duplicate_delivery_does_not_call_the_provider_again()
    {
        await Consumer().ConsumeAsync(_event, Ct);
        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Single(_provider.Requests);
        Assert.Single(_store.Outbox);
    }

    [Fact]
    public async Task Item_not_pending_is_not_dispatched()
    {
        PayoutItemStateService.MarkFailed(_item, FailureCodes.InvalidRow, "bad", Now.UtcDateTime);

        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Empty(_provider.Requests);
        Assert.Empty(_store.Outbox);
        Assert.Contains((_event.EventId, PayoutDisbursementConsumer.ConsumerName), _store.Inbox);
    }

    [Fact]
    public async Task Succeeded_event_already_staged_by_webhook_is_a_no_op()
    {
        _store.Outbox.Add(new PayoutItemSucceededEvent(DeterministicId.ForPayoutSucceeded(_item.Id), Guid.NewGuid(), Now.UtcDateTime, _event.TenantId, _item.Id, "WEBHOOK-REF"));

        await Consumer().ConsumeAsync(_event, Ct);

        Assert.Single(_store.Outbox);
    }
}
