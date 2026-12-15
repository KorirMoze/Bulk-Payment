namespace PayRail.Worker;

/// <summary>Settings for <see cref="Workers.BatchIngestionWorker"/> (<c>Workers:Ingestion</c>).</summary>
public sealed class IngestionWorkerOptions
{
    public const string SectionName = "Workers:Ingestion";

    /// <summary>Set to false to run this worker without ingestion (for example a consumers-only deployment).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often to look for uploaded batches.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>The most batches to start per poll.</summary>
    public int BatchesPerPoll { get; set; } = 10;
}

/// <summary>Settings for <see cref="Workers.BatchFinalizerWorker"/> (<c>Workers:Finalizer</c>).</summary>
public sealed class FinalizerWorkerOptions
{
    public const string SectionName = "Workers:Finalizer";

    /// <summary>Set to false to run this worker without the finalizer.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often to check whether processing batches are finished.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The most batches to check per poll.</summary>
    public int BatchesPerPoll { get; set; } = 100;
}
