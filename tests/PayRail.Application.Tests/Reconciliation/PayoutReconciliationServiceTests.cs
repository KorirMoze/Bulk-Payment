using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PayRail.Application.Abstractions.Operations;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Reconciliation;
using PayRail.Application.Tests.Fakes;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Application.Tests.Reconciliation;

public sealed class PayoutReconciliationServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly InMemoryStore _store = new();
    private readonly FakeProvider _provider = new();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly RecordingAlerts _alerts = new();
    private readonly PayoutItem _item;
    private readonly PayoutBatch _batch;

    public PayoutReconciliationServiceTests()
    {
        var tenantId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        _batch = new PayoutBatchFactory().Create(Guid.NewGuid(), tenantId, accountId, "KES", "f.csv", "k", "KES", 10, Guid.NewGuid(), Start.UtcDateTime);
        _item = new PayoutItemFactory().CreatePending(tenantId, _batch.Id, accountId, 1, "254712345104", new Money(10m, "KES"), null, Start.UtcDateTime);
        PayoutItemStateService.MarkProcessing(_item, Start.UtcDateTime);
        _store.Items[_item.Id] = _item;
        _store.Batches[_batch.Id] = _batch;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PayoutReconciliationService Service() => new(
        _store, _store, _store, _store, _provider, _alerts,
        Options.Create(new ReconciliationOptions { MaxAge = TimeSpan.FromHours(24) }),
        _time, NullLogger<PayoutReconciliationService>.Instance);

    [Fact]
    public async Task Provider_success_stages_succeeded_event_with_batch_correlation()
    {
        _provider.Status = new ProviderStatusResult(ProviderPayoutState.Succeeded, "MPESA-77", null, null);

        Assert.Equal(ReconciliationOutcome.Succeeded, await Service().ReconcileAsync(_item.Id, Ct));

        var e = Assert.IsType<PayoutItemSucceededEvent>(Assert.Single(_store.Outbox));
        Assert.Equal(DeterministicId.ForPayoutSucceeded(_item.Id), e.EventId);
        Assert.Equal(_batch.CorrelationId, e.CorrelationId);
        Assert.Equal("MPESA-77", e.ProviderReference);
    }

    [Fact]
    public async Task Provider_failure_stages_failed_event()
    {
        _provider.Status = new ProviderStatusResult(ProviderPayoutState.Failed, null, "INVALID_RECIPIENT", "nope");

        Assert.Equal(ReconciliationOutcome.Failed, await Service().ReconcileAsync(_item.Id, Ct));

        Assert.IsType<PayoutItemFailedEvent>(Assert.Single(_store.Outbox));
    }

    [Theory]
    [InlineData(ProviderPayoutState.Pending)]
    [InlineData(ProviderPayoutState.NotFound)]
    [InlineData(ProviderPayoutState.Unknown)]
    public async Task Unresolved_status_before_max_age_does_nothing(ProviderPayoutState state)
    {
        _provider.Status = new ProviderStatusResult(state, null, null, null);
        _time.Advance(TimeSpan.FromHours(23));

        Assert.Equal(ReconciliationOutcome.StillPending, await Service().ReconcileAsync(_item.Id, Ct));

        Assert.Empty(_store.Outbox);
        Assert.Empty(_alerts.Raised);
        Assert.Equal(PayoutStatus.Processing, _item.Status);
    }

    [Theory]
    [InlineData(ProviderPayoutState.Pending)]
    [InlineData(ProviderPayoutState.NotFound)]
    [InlineData(ProviderPayoutState.Unknown)]
    public async Task Unresolved_status_after_max_age_alerts_and_never_fails_the_item(ProviderPayoutState state)
    {
        _provider.Status = new ProviderStatusResult(state, null, null, null);
        _time.Advance(TimeSpan.FromHours(25));

        Assert.Equal(ReconciliationOutcome.EscalatedForManualReview, await Service().ReconcileAsync(_item.Id, Ct));

        Assert.Empty(_store.Outbox);
        Assert.Equal(_item.Id, Assert.Single(_alerts.Raised));
        Assert.Equal(PayoutStatus.Processing, _item.Status);
    }

    [Fact]
    public async Task Items_no_longer_processing_are_skipped()
    {
        PayoutItemStateService.MarkSucceeded(_item, "X", Start.UtcDateTime);

        Assert.Equal(ReconciliationOutcome.Skipped, await Service().ReconcileAsync(_item.Id, Ct));
        Assert.Empty(_provider.StatusQueries);
    }

    [Fact]
    public async Task Event_already_staged_by_webhook_is_a_no_op()
    {
        _provider.Status = new ProviderStatusResult(ProviderPayoutState.Succeeded, "R", null, null);
        await Service().ReconcileAsync(_item.Id, Ct);

        await Service().ReconcileAsync(_item.Id, Ct);

        Assert.Single(_store.Outbox);
    }

    private sealed class RecordingAlerts : IOperationalAlerts
    {
        public List<Guid> Raised { get; } = [];

        public void PayoutNeedsManualReview(Guid tenantId, Guid payoutItemId, TimeSpan age, string reason) => Raised.Add(payoutItemId);
    }
}
