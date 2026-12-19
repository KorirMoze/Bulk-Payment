using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class PayoutBatchStatusChangeTests
{
    private static PayoutBatch NewBatch() => new PayoutBatchFactory().Create(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "KES", "payouts.csv", "key.csv", "KES", 10, Guid.NewGuid(), DateTime.UtcNow);

    [Fact]
    public void Records_the_change_just_applied_to_the_batch()
    {
        var batch = NewBatch();
        var at = new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

        PayoutBatchStateService.StartIngestion(batch);
        var change = new PayoutBatchStatusChangeFactory().Record(batch, BatchStatus.Uploaded, reason: null, at);

        Assert.Equal(BatchStatus.Uploaded, change.FromStatus);
        Assert.Equal(BatchStatus.Ingesting, change.ToStatus);
        Assert.Equal(batch.Id, change.BatchId);
        Assert.Equal(batch.TenantId, change.TenantId);
        Assert.Equal(batch.CorrelationId, change.CorrelationId);
        Assert.Equal(at, change.OccurredOnUtc);
        Assert.NotEqual(Guid.Empty, change.Id);
    }

    [Fact]
    public void Creation_row_has_no_from_status()
    {
        var batch = NewBatch();

        var change = new PayoutBatchStatusChangeFactory().Record(batch, fromStatus: null, reason: null, DateTime.UtcNow);

        Assert.Null(change.FromStatus);
        Assert.Equal(BatchStatus.Uploaded, change.ToStatus);
    }

    [Fact]
    public void Recording_when_nothing_changed_throws()
    {
        var batch = NewBatch();

        Assert.Throws<DomainException>(() => new PayoutBatchStatusChangeFactory().Record(batch, BatchStatus.Uploaded, null, DateTime.UtcNow));
    }

    [Fact]
    public void Long_reasons_are_truncated_to_the_column_size()
    {
        var batch = NewBatch();
        PayoutBatchStateService.StartIngestion(batch);
        PayoutBatchStateService.CompleteIngestion(batch, 0, Money.Zero("KES"));

        var change = new PayoutBatchStatusChangeFactory().Record(batch, BatchStatus.Ingesting, new string('x', 2_000), DateTime.UtcNow);

        Assert.Equal(PayoutBatchStatusChangeFactory.MaxReasonLength, change.Reason!.Length);
    }
}
