using Microsoft.Extensions.Options;
using PayRail.Worker.Services;

namespace PayRail.Worker.Workers;

/// <summary>Every <c>Workers:Finalizer:PollInterval</c>, closes batches whose payouts have all finished.</summary>
public sealed class BatchFinalizerWorker(
    BatchFinalizerWorkerService service,
    IOptions<FinalizerWorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<BatchFinalizerWorker> logger)
    : PollingWorker<BatchFinalizerWorkerService>(service, timeProvider, logger)
{
    protected override bool Enabled => options.Value.Enabled;

    protected override TimeSpan PollInterval => options.Value.PollInterval;
}
