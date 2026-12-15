using Microsoft.Extensions.Options;
using PayRail.Worker.Services;

namespace PayRail.Worker.Workers;

/// <summary>Every <c>Workers:Ingestion:PollInterval</c>, ingests newly uploaded files.</summary>
public sealed class BatchIngestionWorker(
    IBatchIngestionWorkerService service,
    IOptions<IngestionWorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<BatchIngestionWorker> logger)
    : PollingWorker<IBatchIngestionWorkerService>(service, timeProvider, logger)
{
    protected override bool Enabled => options.Value.Enabled;

    protected override TimeSpan PollInterval => options.Value.PollInterval;
}
