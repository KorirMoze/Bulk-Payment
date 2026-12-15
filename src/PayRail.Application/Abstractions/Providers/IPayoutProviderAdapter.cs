using PayRail.Domain.Common;

namespace PayRail.Application.Abstractions.Providers;

/// <summary>
/// Outbound port to a payout rail (mobile money, bank transfer). <see cref="DisbursementRequest.PayoutItemId"/>
/// is the provider idempotency key, so a retried call can never create a second payout (§4.2).
/// Adapters classify every outcome; an unclear one (timeout, reset, 5xx after send) is
/// <see cref="DisbursementOutcome.Unknown"/>, never a failure.
/// </summary>
public interface IPayoutProviderAdapter
{
    string ProviderCode { get; }

    Task<DisbursementResult> DisburseAsync(DisbursementRequest request, CancellationToken cancellationToken);

    Task<ProviderStatusResult> GetStatusAsync(Guid payoutItemId, CancellationToken cancellationToken);
}

public sealed record DisbursementRequest(
    Guid PayoutItemId,
    Guid TenantId,
    string RecipientIdentifier,
    Money Amount,
    string? ExternalReference);

public enum DisbursementOutcome
{
    /// <summary>Settlement confirmed synchronously.</summary>
    Settled,

    /// <summary>Accepted; the provider settles asynchronously and reports through a webhook.</summary>
    Accepted,

    /// <summary>Definitively rejected (e.g. invalid MSISDN). Safe to release funds.</summary>
    TerminalRejection,

    /// <summary>The request may or may not have been executed. Never release funds; reconcile.</summary>
    Unknown,
}

public sealed record DisbursementResult(DisbursementOutcome Outcome, string? ProviderReference, string? FailureCode, string? FailureReason)
{
    public static DisbursementResult Settled(string providerReference) => new(DisbursementOutcome.Settled, providerReference, null, null);

    public static DisbursementResult Accepted(string? providerReference) => new(DisbursementOutcome.Accepted, providerReference, null, null);

    public static DisbursementResult Rejected(string code, string reason) => new(DisbursementOutcome.TerminalRejection, null, code, reason);

    public static DisbursementResult Unknown(string reason) => new(DisbursementOutcome.Unknown, null, null, reason);
}

public enum ProviderPayoutState
{
    Succeeded,
    Failed,
    Pending,
    NotFound,
    Unknown,
}

public sealed record ProviderStatusResult(ProviderPayoutState State, string? ProviderReference, string? FailureCode, string? FailureReason)
{
    public static ProviderStatusResult Unknown(string reason) => new(ProviderPayoutState.Unknown, null, null, reason);
}
