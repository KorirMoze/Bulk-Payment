using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Batches;
using PayRail.Domain.Batches;

namespace PayRail.Infrastructure.Workers;

public sealed class FinalizerWorkerOptions
{
    public const string SectionName = "Workers:Finalizer";

    public bool Enabled { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    public int BatchesPerPoll { get; set; } = 100;
}

/// <summary>Periodically finalizes <c>Processing</c> batches whose items are all terminal.</summary>
internal sealed class BatchFinalizerWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<FinalizerWorkerOptions> options,
    ILogger<BatchFinalizerWorker> logger) : BackgroundService
{
    private static readonly BatchStatus[] Processing = [BatchStatus.Processing];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.PollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Batch finalizer cycle failed");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<BatchRef> processing;
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<TenantContext>().UseSystemScope();
            processing = await scope.ServiceProvider.GetRequiredService<IPayoutBatchRepository>()
                .ListByStatusAsync(Processing, options.Value.BatchesPerPoll, cancellationToken);
        }

        foreach (var batch in processing)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<TenantContext>().SetTenant(batch.TenantId);
            await scope.ServiceProvider.GetRequiredService<BatchFinalizer>().TryFinalizeAsync(batch.Id, cancellationToken);
        }
    }
}
