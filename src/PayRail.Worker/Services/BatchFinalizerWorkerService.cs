using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Batches;
using PayRail.Domain.Batches;
using PayRail.Application.Tenancy;

namespace PayRail.Worker.Services;

/// <summary>
/// One finalizer pass: for each <c>Processing</c> batch, check whether every payout has succeeded or failed and, if
/// so, close the batch as <c>Completed</c>, <c>PartiallyFailed</c> or <c>Failed</c>. Payout consumers never touch
/// the batch row (§3.3); this is the only place that closes it.
/// The counting rules live in <see cref="BatchFinalizer"/> (Application).
/// </summary>
public sealed class BatchFinalizerWorkerService(
    IServiceScopeFactory scopeFactory,
    IOptions<FinalizerWorkerOptions> options,
    ILogger<BatchFinalizerWorkerService> logger) : IBatchFinalizerWorkerService
{
    private static readonly BatchStatus[] Processing = [BatchStatus.Processing];

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        foreach (var batch in await FindProcessingBatchesAsync(cancellationToken))
        {
            await TryFinalizeAsync(batch, cancellationToken);
        }
    }

    private async Task<IReadOnlyList<BatchRef>> FindProcessingBatchesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope(); // look across all tenants
        return await scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>()
            .ListByStatusAsync(Processing, options.Value.BatchesPerPoll, cancellationToken);
    }

    private async Task TryFinalizeAsync(BatchRef batch, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(batch.TenantId);
        try
        {
            await scope.ServiceProvider.GetRequiredService<BatchFinalizer>().TryFinalizeAsync(batch.Id, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Finalizing batch {BatchId} failed; it will be checked again on the next pass", batch.Id);
        }
    }
}
