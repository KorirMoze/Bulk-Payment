using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;
using PayRail.Infrastructure.Factories;

namespace PayRail.Domain.Tests;

public sealed class PayoutBatchTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);

    private static PayoutBatch NewBatch(string currency = "KES", string accountCurrency = "KES", int chunkSize = 500) =>
        new PayoutBatchFactory().Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), accountCurrency, "payroll.csv", "t/b.csv", currency, chunkSize, Guid.NewGuid(), Now);

    private static PayoutBatch ProcessingBatch(int expected)
    {
        var batch = NewBatch();
        PayoutBatchStateService.StartIngestion(batch);
        PayoutBatchStateService.CompleteIngestion(batch, expected, new Money(1_000m, "KES"));
        return batch;
    }

    [Fact]
    public void Happy_path_transitions()
    {
        var batch = NewBatch();
        Assert.Equal(BatchStatus.Uploaded, batch.Status);

        PayoutBatchStateService.StartIngestion(batch);
        Assert.Equal(BatchStatus.Ingesting, batch.Status);

        PayoutBatchStateService.CompleteIngestion(batch, 3, new Money(300m, "KES"));
        Assert.Equal(BatchStatus.Processing, batch.Status);
        Assert.Equal(3, batch.ExpectedItemCount);
        Assert.Equal(300m, batch.TotalAmount);

        PayoutBatchStateService.Finalize(batch, 3, 0, Now.AddHours(1));
        Assert.Equal(BatchStatus.Completed, batch.Status);
        Assert.Equal(Now.AddHours(1), batch.CompletedOnUtc);
    }

    [Theory]
    [InlineData(5, 0, BatchStatus.Completed)]
    [InlineData(3, 2, BatchStatus.PartiallyFailed)]
    [InlineData(0, 5, BatchStatus.Failed)]
    public void Finalize_derives_terminal_status(int succeeded, int failed, BatchStatus expected)
    {
        var batch = ProcessingBatch(5);

        PayoutBatchStateService.Finalize(batch, succeeded, failed, Now);

        Assert.Equal(expected, batch.Status);
    }

    [Fact]
    public void Finalize_requires_all_items_terminal()
    {
        var batch = ProcessingBatch(5);

        Assert.Throws<DomainException>(() => PayoutBatchStateService.Finalize(batch, 2, 2, Now));
        Assert.Equal(BatchStatus.Processing, batch.Status);
    }

    [Fact]
    public void Empty_batch_finalizes_as_completed()
    {
        var batch = ProcessingBatch(0);

        PayoutBatchStateService.Finalize(batch, 0, 0, Now);

        Assert.Equal(BatchStatus.Completed, batch.Status);
    }

    [Fact]
    public void Out_of_order_transitions_throw()
    {
        var batch = NewBatch();

        Assert.Throws<DomainException>(() => PayoutBatchStateService.CompleteIngestion(batch, 1, new Money(1m, "KES")));
        Assert.Throws<DomainException>(() => PayoutBatchStateService.Finalize(batch, 0, 0, Now));

        PayoutBatchStateService.StartIngestion(batch);
        Assert.Throws<DomainException>(() => PayoutBatchStateService.StartIngestion(batch));
        Assert.Throws<DomainException>(() => PayoutBatchStateService.Finalize(batch, 0, 0, Now));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public void Any_transition_from_terminal_state_throws(int succeeded, int failed)
    {
        var batch = ProcessingBatch(succeeded + failed);
        PayoutBatchStateService.Finalize(batch, succeeded, failed, Now);

        Assert.Throws<DomainException>(() => PayoutBatchStateService.StartIngestion(batch));
        Assert.Throws<DomainException>(() => PayoutBatchStateService.CompleteIngestion(batch, 1, new Money(1m, "KES")));
        Assert.Throws<DomainException>(() => PayoutBatchStateService.Finalize(batch, succeeded, failed, Now));
    }

    [Fact]
    public void Batch_currency_must_match_account_currency()
    {
        Assert.Throws<DomainException>(() => NewBatch(currency: "UGX", accountCurrency: "KES"));
    }

    [Fact]
    public void Complete_ingestion_rejects_currency_mismatch()
    {
        var batch = NewBatch();
        PayoutBatchStateService.StartIngestion(batch);

        Assert.Throws<DomainException>(() => PayoutBatchStateService.CompleteIngestion(batch, 1, new Money(1m, "USD")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(PayoutBatch.MaxChunkSize + 1)]
    public void Chunk_size_is_bounded(int chunkSize)
    {
        Assert.Throws<DomainException>(() => NewBatch(chunkSize: chunkSize));
    }
}
