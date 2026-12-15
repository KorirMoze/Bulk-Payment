using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Ingestion;
using PayRail.Domain.Batches;

namespace PayRail.Infrastructure.Workers;

/// <summary>
/// Picks up batches in <c>Uploaded</c> or <c>Ingesting</c> and ingests them. A batch left in <c>Ingesting</c>
/// by a crashed process is simply ingested again from byte 0; committed chunks are skipped (§5.3).
/// </summary>
internal sealed class BatchIngestionWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<IngestionWorkerOptions> options,
    ILogger<BatchIngestionWorker> logger) : BackgroundService
{
    private static readonly BatchStatus[] Ingestable = [BatchStatus.Uploaded, BatchStatus.Ingesting];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.PollInterval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Batch ingestion poll failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<BatchRef> pending;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope();
            pending = await scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>()
                .ListByStatusAsync(Ingestable, options.Value.BatchesPerPoll, cancellationToken);
        }

        foreach (var batch in pending)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(batch.TenantId);
            try
            {
                await scope.ServiceProvider.GetRequiredService<BatchIngestionService>().IngestAsync(batch.Id, cancellationToken);
            }
            catch (InvalidPayoutFileException ex)
            {
                // The upload endpoint validates the header, so this indicates a corrupted file: needs an operator.
                logger.LogCritical(ex, "Batch {BatchId} file cannot be read; manual intervention required", batch.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ingestion of batch {BatchId} failed; it will be retried from byte 0", batch.Id);
            }
        }
    }
}
