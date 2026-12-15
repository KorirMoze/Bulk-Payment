namespace PayRail.Application.Abstractions.Providers;

public sealed record ProviderStatusResult(ProviderPayoutState State, string? ProviderReference, string? FailureCode, string? FailureReason)
{
    public static ProviderStatusResult Unknown(string reason) => new(ProviderPayoutState.Unknown, null, null, reason);
}
