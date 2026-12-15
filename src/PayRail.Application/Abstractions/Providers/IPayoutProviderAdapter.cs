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
