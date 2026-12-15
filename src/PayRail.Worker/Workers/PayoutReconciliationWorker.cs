using Microsoft.Extensions.Options;
using PayRail.Application.Reconciliation;
using PayRail.Worker.Services;

namespace PayRail.Worker.Workers;

/// <summary>Every <c>Reconciliation:PollInterval</c>, follows up on payouts whose outcome is unclear.</summary>
public sealed class PayoutReconciliationWorker(
    IPayoutReconciliationWorkerService service,
    IOptions<ReconciliationOptions> options,
    TimeProvider timeProvider,
    ILogger<PayoutReconciliationWorker> logger)
    : PollingWorker<IPayoutReconciliationWorkerService>(service, timeProvider, logger)
{
    protected override bool Enabled => options.Value.Enabled;

    protected override TimeSpan PollInterval => options.Value.PollInterval;
}
