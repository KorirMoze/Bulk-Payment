using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Common;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;

namespace PayRail.Application.Payouts;

/// <summary>
/// Sends one payout to the provider (§4.2).
/// <list type="number">
/// <item>Transaction A: inbox row + <c>MarkProcessing()</c>, committed <em>before</em> the external call, so a
/// concurrent or redelivered copy can never send the payout twice.</item>
/// <item>Provider call with <c>PayoutItem.Id</c> as idempotency key.</item>
/// <item>Transaction B by outcome: Settled → succeeded event; Accepted → nothing (webhook will come);
/// TerminalRejection → failed event; Unknown → nothing (reconciliation). Never a failed event for Unknown.</item>
/// </list>
/// </summary>
public sealed class PayoutDisbursementConsumer(
    IPayoutItemRepository items,
    IInbox inbox,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    IPayoutProviderAdapter provider,
    TimeProvider timeProvider,
    ILogger<PayoutDisbursementConsumer> logger) : IIntegrationEventConsumer<PayoutItemRequestedEvent>
{
    public const string ConsumerName = nameof(PayoutDisbursementConsumer);

    public async Task ConsumeAsync(PayoutItemRequestedEvent integrationEvent, CancellationToken cancellationToken)
    {
        var claimed = await ConcurrencyRetry.ExecuteAsync(
            unitOfWork, logger, "Disbursement.MarkProcessing", ct => ClaimAsync(integrationEvent, ct), cancellationToken);
        if (claimed is null)
        {
            return;
        }

        var result = await DisburseAsync(claimed, cancellationToken);
        await ConcurrencyRetry.ExecuteAsync(
            unitOfWork, logger, "Disbursement.RecordOutcome", ct => RecordOutcomeAsync(integrationEvent, claimed, result, ct), cancellationToken);
    }

    private async Task<DisbursementRequest?> ClaimAsync(PayoutItemRequestedEvent e, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        inbox.Add(e.EventId, ConsumerName, e.TenantId);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            logger.LogInformation("Duplicate {EventType} {EventId}; already handled", nameof(PayoutItemRequestedEvent), e.EventId);
            return null;
        }

        var item = await items.GetAsync(e.PayoutItemId, cancellationToken)
            ?? throw new InvalidOperationException($"Payout item {e.PayoutItemId} referenced by event {e.EventId} does not exist.");

        if (item.Status != PayoutStatus.Pending)
        {
            logger.LogWarning("Payout item {PayoutItemId} is {Status}, not Pending; not dispatching", item.Id, item.Status);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        PayoutItemStateService.MarkProcessing(item, timeProvider.GetUtcNow().UtcDateTime);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        unitOfWork.ClearChanges();

        return new DisbursementRequest(item.Id, item.TenantId, item.RecipientIdentifier, item.Amount, item.ExternalReference);
    }

    private async Task<DisbursementResult> DisburseAsync(DisbursementRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var result = await provider.DisburseAsync(request, cancellationToken);
            logger.LogInformation(
                "Provider {Provider} returned {Outcome} for payout {PayoutItemId} to {Recipient}",
                provider.ProviderCode,
                result.Outcome,
                request.PayoutItemId,
                PiiMask.Mask(request.RecipientIdentifier));
            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // An adapter should classify everything itself; anything that escapes is, by definition, unclear.
            logger.LogError(ex, "Provider call for payout {PayoutItemId} threw; outcome is Unknown and left for reconciliation", request.PayoutItemId);
            return DisbursementResult.Unknown(ex.GetType().Name);
        }
    }

    private async Task RecordOutcomeAsync(PayoutItemRequestedEvent e, DisbursementRequest request, DisbursementResult result, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        switch (result.Outcome)
        {
            case DisbursementOutcome.Settled:
                await StageAsync(new PayoutItemSucceededEvent(
                    DeterministicId.ForPayoutSucceeded(request.PayoutItemId), e.CorrelationId, now, e.TenantId, request.PayoutItemId,
                    result.ProviderReference ?? request.PayoutItemId.ToString("N")), cancellationToken);
                break;

            case DisbursementOutcome.TerminalRejection:
                await StageAsync(new PayoutItemFailedEvent(
                    DeterministicId.ForPayoutFailed(request.PayoutItemId), e.CorrelationId, now, e.TenantId, request.PayoutItemId,
                    result.FailureCode ?? FailureCodes.ProviderRejected, result.FailureReason ?? "Rejected by provider."), cancellationToken);
                break;

            case DisbursementOutcome.Accepted:
                if (result.ProviderReference is { } reference)
                {
                    var item = await items.GetAsync(request.PayoutItemId, cancellationToken);
                    if (item is { Status: PayoutStatus.Processing })
                    {
                        PayoutItemStateService.AttachProviderReference(item, reference, now);
                        await unitOfWork.SaveChangesAsync(cancellationToken);
                    }

                    unitOfWork.ClearChanges();
                }

                logger.LogInformation("Payout {PayoutItemId} accepted; awaiting provider confirmation", request.PayoutItemId);
                break;

            case DisbursementOutcome.Unknown:
                // Never stage PayoutItemFailedEvent here: releasing funds for a payout that may have gone out = double payment.
                logger.LogWarning(
                    "Payout {PayoutItemId} outcome unknown ({Reason}); left in Processing for reconciliation",
                    request.PayoutItemId,
                    result.FailureReason);
                break;

            default:
                throw new InvalidOperationException($"Unhandled disbursement outcome {result.Outcome}.");
        }
    }

    private async Task StageAsync(ITenantScopedEvent integrationEvent, CancellationToken cancellationToken)
    {
        outbox.Add(integrationEvent);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            // A verified webhook or reconciliation already staged the same deterministic event.
            logger.LogInformation("Event {EventId} was already staged", integrationEvent.EventId);
        }
        finally
        {
            unitOfWork.ClearChanges();
        }
    }
}
