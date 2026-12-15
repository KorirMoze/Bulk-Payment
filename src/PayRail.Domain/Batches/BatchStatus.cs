namespace PayRail.Domain.Batches;

public enum BatchStatus
{
    Uploaded = 0,
    Ingesting = 1,
    Processing = 2,
    Completed = 3,
    PartiallyFailed = 4,
    Failed = 5,
}

public static class BatchStatusExtensions
{
    public static bool IsTerminal(this BatchStatus status) =>
        status is BatchStatus.Completed or BatchStatus.PartiallyFailed or BatchStatus.Failed;
}
