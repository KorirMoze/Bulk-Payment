using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class PayoutItemTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Guid BatchId = Guid.NewGuid();

    private static PayoutItem Pending(int line = 1) =>
        new PayoutItemFactory().CreatePending(Guid.NewGuid(), BatchId, Guid.NewGuid(), line, "254712345104", new Money(100m, "KES"), "REF-1", Now);

    private static PayoutItem Processing()
    {
        var item = Pending();
        PayoutItemStateService.MarkProcessing(item, Now);
        return item;
    }

    [Fact]
    public void Id_is_deterministic_from_batch_and_line()
    {
        Assert.Equal(DeterministicId.ForPayoutItem(BatchId, 4), Pending(4).Id);
    }

    [Fact]
    public void Pending_to_processing_to_succeeded()
    {
        var item = Pending();
        PayoutItemStateService.MarkProcessing(item, Now.AddMinutes(1));
        Assert.Equal(PayoutStatus.Processing, item.Status);

        PayoutItemStateService.MarkSucceeded(item, "MPESA-123", Now.AddMinutes(2));
        Assert.Equal(PayoutStatus.Succeeded, item.Status);
        Assert.Equal("MPESA-123", item.ProviderReference);
        Assert.Equal(Now.AddMinutes(2), item.UpdatedOnUtc);
    }

    [Fact]
    public void Processing_to_failed()
    {
        var item = Processing();

        PayoutItemStateService.MarkFailed(item, "INVALID_RECIPIENT", "Unknown MSISDN", Now);

        Assert.Equal(PayoutStatus.Failed, item.Status);
        Assert.Equal("INVALID_RECIPIENT", item.FailureCode);
        Assert.Equal("Unknown MSISDN", item.FailureReason);
    }

    [Fact]
    public void Pending_to_failed_on_validation()
    {
        var item = Pending();

        PayoutItemStateService.MarkFailed(item, FailureCodes.InvalidRow, "bad", Now);

        Assert.Equal(PayoutStatus.Failed, item.Status);
    }

    [Fact]
    public void Rejected_items_are_created_failed()
    {
        var item = new PayoutItemFactory().CreateRejected(Guid.NewGuid(), BatchId, Guid.NewGuid(), 9, null, Money.Zero("KES"), null, FailureCodes.InvalidRow, "Amount is not a number", Now);

        Assert.Equal(PayoutStatus.Failed, item.Status);
        Assert.Equal(FailureCodes.InvalidRow, item.FailureCode);
    }

    [Fact]
    public void Pending_to_succeeded_is_forbidden()
    {
        var item = Pending();

        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkSucceeded(item, "X", Now));
        Assert.Equal(PayoutStatus.Pending, item.Status);
    }

    [Fact]
    public void Transitions_out_of_succeeded_are_forbidden()
    {
        var item = Processing();
        PayoutItemStateService.MarkSucceeded(item, "X", Now);

        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkFailed(item, "C", "R", Now));
        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkProcessing(item, Now));
        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkSucceeded(item, "Y", Now));
    }

    [Fact]
    public void Transitions_out_of_failed_are_forbidden()
    {
        var item = Processing();
        PayoutItemStateService.MarkFailed(item, "C", "R", Now);

        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkSucceeded(item, "X", Now));
        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkProcessing(item, Now));
        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkFailed(item, "C", "R", Now));
    }

    [Fact]
    public void Processing_twice_is_forbidden()
    {
        var item = Processing();

        Assert.Throws<DomainException>(() => PayoutItemStateService.MarkProcessing(item, Now));
    }

    [Fact]
    public void Pending_item_requires_positive_amount()
    {
        Assert.Throws<DomainException>(() =>
            new PayoutItemFactory().CreatePending(Guid.NewGuid(), BatchId, Guid.NewGuid(), 1, "2547", Money.Zero("KES"), null, Now));
    }

    [Fact]
    public void Failure_reason_is_truncated()
    {
        var item = Pending();

        PayoutItemStateService.MarkFailed(item, "C", new string('x', 2_000), Now);

        Assert.Equal(PayoutItem.MaxFailureReasonLength, item.FailureReason!.Length);
    }
}
