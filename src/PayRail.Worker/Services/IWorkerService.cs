namespace PayRail.Worker.Services;

/// <summary>
/// One pass of background work: find what is due right now and process it. A worker in <c>Workers/</c> decides
/// <i>when</i> to call this; the service decides <i>what</i> happens. Implementations must be safe to run in
/// several worker processes at the same time.
/// </summary>
public interface IWorkerService
{
    Task RunOnceAsync(CancellationToken cancellationToken);
}
