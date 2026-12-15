namespace PayRail.Infrastructure.Workers;

public sealed class IngestionWorkerOptions
{
    public const string SectionName = "Workers:Ingestion";

    public bool Enabled { get; set; } = true;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(2);

    public int BatchesPerPoll { get; set; } = 10;
}
