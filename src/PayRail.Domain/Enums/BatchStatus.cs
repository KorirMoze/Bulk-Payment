namespace PayRail.Domain.Enums;

public enum BatchStatus
{
    Uploaded = 0,
    Ingesting = 1,
    Processing = 2,
    Completed = 3,
    PartiallyFailed = 4,
    Failed = 5,
}
