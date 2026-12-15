using PayRail.Domain.Enums;
namespace PayRail.Domain.Extensions;

public static class BatchStatusExtensions
{
    public static bool IsTerminal(this BatchStatus status) =>
        status is BatchStatus.Completed or BatchStatus.PartiallyFailed or BatchStatus.Failed;
}
