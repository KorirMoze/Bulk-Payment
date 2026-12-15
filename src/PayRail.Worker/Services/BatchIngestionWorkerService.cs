using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Ingestion;
using PayRail.Domain.Batches;
using PayRail.Application.Tenancy;

namespace PayRail.Worker.Services;

/// <summary>
/// One ingestion pass: find batches waiting to be ingested and ingest each one in its tenant's scope.
/// <list type="bullet">
/// <item>Picks up <c>Uploaded</c> batches, and <c>Ingesting</c> ones left behind by a crashed worker. Those are simply
/// read again from byte 0; chunks that were already committed are skipped (§5.3).</item>
/// <item>One bad batch never blocks the others: its error is logged and it is retried on the next pass.</item>
/// </list>
/// The ingestion rules themselves live in <see cref="BatchIngestionService"/> (Application).
/// </summary>
public sealed class BatchIngestionWorkerService(
    IServiceScopeFactory scopeFactory,
    IOptions<IngestionWorkerOptions> options,
    ILogger<BatchIngestionWorkerService> logger) : IBatchIngestionWorkerService
{
    private static readonly BatchStatus[] WaitingForIngestion = [BatchStatus.Uploaded, BatchStatus.Ingesting];

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        foreach (var batch in await FindWaitingBatchesAsync(cancellationToken))
        {
            await IngestAsync(batch, cancellationToken);
        }
    }

    private async Task<IReadOnlyList<BatchRef>> FindWaitingBatchesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope(); // look across all tenants
        return await scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>()
            .ListByStatusAsync(WaitingForIngestion, options.Value.BatchesPerPoll, cancellationToken);
    }

    private async Task IngestAsync(BatchRef batch, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(batch.TenantId);
        try
        {
            await scope.ServiceProvider.GetRequiredService<BatchIngestionService>().IngestAsync(batch.Id, cancellationToken);
        }
        catch (InvalidPayoutFileException ex)
        {
            // The upload endpoint already checked the header, so this means a corrupted file: a person must look.
            logger.LogCritical(ex, "Batch {BatchId} file cannot be read; manual intervention required", batch.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Ingestion of batch {BatchId} failed; it will be retried from byte 0", batch.Id);
        }
    }
}
