using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Common;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Webhooks;

/// <summary>
/// A provider callback whose HMAC signature was already verified at the edge.
/// TODO(decision): provider payload schemas are not specified; this is the canonical shape adapters map to.
/// </summary>
public sealed record ProviderWebhookCommand(
    string ProviderCode,
    string ProviderEventId,
    Guid PayoutItemId,
    string Status,
    string? ProviderReference,
    string? FailureCode,
    string? FailureReason);

public enum ProviderWebhookOutcome
{
    Staged,
    Duplicate,
    Ignored,
}

/// <summary>
/// §4.3: in one transaction, insert an inbox row keyed by the provider's event id and stage the matching
/// succeeded/failed event. No domain methods run here and nothing is published. Runs in system scope
/// (webhooks carry no tenant credentials); the tenant comes from the payout item.
/// </summary>
public sealed class ProviderWebhookHandler(
    ITenantContext tenant,
    IPayoutItemRepository items,
    IPayoutBatchRepository batches,
    IInbox inbox,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<ProviderWebhookHandler> logger) : ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome>
{
    public async Task<ProviderWebhookOutcome> HandleAsync(ProviderWebhookCommand command, CancellationToken cancellationToken)
    {
        if (!tenant.IsSystem)
        {
            throw new InvalidOperationException("Provider webhooks are processed in system scope.");
        }

        if (string.IsNullOrWhiteSpace(command.ProviderEventId) || command.PayoutItemId == Guid.Empty)
        {
            throw new RequestValidationException("eventId", "Provider event id and payout reference are required.");
        }

        var consumerName = $"ProviderWebhook:{command.ProviderCode}";
        var messageId = DeterministicId.Create($"webhook:{command.ProviderCode}:{command.ProviderEventId}");

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var item = await items.GetAsync(command.PayoutItemId, cancellationToken)
            ?? throw new NotFoundException("Payout item", command.PayoutItemId);
        var batch = await batches.GetAsync(item.BatchId, cancellationToken);
        unitOfWork.ClearChanges();

        inbox.Add(messageId, consumerName, item.TenantId);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var correlationId = batch?.CorrelationId ?? item.BatchId;
        ITenantScopedEvent? integrationEvent = command.Status.Trim().ToUpperInvariant() switch
        {
            "SUCCEEDED" or "SETTLED" or "COMPLETED" => new PayoutItemSucceededEvent(
                DeterministicId.ForPayoutSucceeded(item.Id), correlationId, now, item.TenantId, item.Id,
                command.ProviderReference ?? item.ProviderReference ?? item.Id.ToString("N")),
            "FAILED" or "REJECTED" => new PayoutItemFailedEvent(
                DeterministicId.ForPayoutFailed(item.Id), correlationId, now, item.TenantId, item.Id,
                command.FailureCode ?? FailureCodes.ProviderRejected, command.FailureReason ?? "Provider reported failure."),
            _ => null,
        };

        if (integrationEvent is not null)
        {
            outbox.Add(integrationEvent);
        }

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException ex)
        {
            // Either this provider event was already processed, or the same outcome was already staged
            // (sync response / reconciliation). Both mean: nothing more to do.
            logger.LogInformation("Webhook {ProviderEventId} from {Provider} is a duplicate ({Constraint})", command.ProviderEventId, command.ProviderCode, ex.ConstraintName);
            return ProviderWebhookOutcome.Duplicate;
        }

        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation(
            "Webhook {ProviderEventId} from {Provider} for payout {PayoutItemId}: {Status}",
            command.ProviderEventId,
            command.ProviderCode,
            item.Id,
            command.Status);
        return integrationEvent is null ? ProviderWebhookOutcome.Ignored : ProviderWebhookOutcome.Staged;
    }
}
