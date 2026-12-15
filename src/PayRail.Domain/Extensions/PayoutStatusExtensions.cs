using PayRail.Domain.Enums;
namespace PayRail.Domain.Extensions;

public static class PayoutStatusExtensions
{
    public static bool IsTerminal(this PayoutStatus status) => status is PayoutStatus.Succeeded or PayoutStatus.Failed;
}
