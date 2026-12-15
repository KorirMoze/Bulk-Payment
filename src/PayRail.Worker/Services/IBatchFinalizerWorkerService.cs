namespace PayRail.Worker.Services;

/// <summary>One finalizer pass: close every Processing batch whose payouts have all finished. Implemented by <see cref="BatchFinalizerWorkerService"/>.</summary>
public interface IBatchFinalizerWorkerService : IWorkerService;
