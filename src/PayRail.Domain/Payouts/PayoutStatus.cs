namespace PayRail.Domain.Payouts;

public enum PayoutStatus
{
    Pending = 0,
    Processing = 1,
    Succeeded = 2,
    Failed = 3,
}

public static class PayoutStatusExtensions
{
    public static bool IsTerminal(this PayoutStatus status) => status is PayoutStatus.Succeeded or PayoutStatus.Failed;
}
