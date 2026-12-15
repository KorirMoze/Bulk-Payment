namespace PayRail.Application.Abstractions.Providers;

public sealed record DisbursementResult(DisbursementOutcome Outcome, string? ProviderReference, string? FailureCode, string? FailureReason)
{
    public static DisbursementResult Settled(string providerReference) => new(DisbursementOutcome.Settled, providerReference, null, null);

    public static DisbursementResult Accepted(string? providerReference) => new(DisbursementOutcome.Accepted, providerReference, null, null);

    public static DisbursementResult Rejected(string code, string reason) => new(DisbursementOutcome.TerminalRejection, null, code, reason);

    public static DisbursementResult Unknown(string reason) => new(DisbursementOutcome.Unknown, null, null, reason);
}
