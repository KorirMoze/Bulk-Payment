namespace PayRail.Worker.Services;

/// <summary>One reconciliation pass: ask the provider about every payout stuck in Processing. Implemented by <see cref="PayoutReconciliationWorkerService"/>.</summary>
public interface IPayoutReconciliationWorkerService : IWorkerService;
