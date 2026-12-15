using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;

namespace PayRail.Infrastructure.Factories;

public sealed class PayoutItemFactory : IPayoutItemFactory
{
    public PayoutItem CreatePending(
        Guid tenantId,
        Guid batchId,
        Guid accountId,
        int lineNumber,
        string recipientIdentifier,
        Money amount,
        string? externalReference,
        DateTime createdOnUtc)
    {
        if (string.IsNullOrWhiteSpace(recipientIdentifier))
        {
            throw new DomainException("Recipient identifier is required.");
        }

        if (!amount.IsPositive)
        {
            throw new DomainException("Payout amount must be greater than zero.");
        }

        return Build(tenantId, batchId, accountId, lineNumber, recipientIdentifier.Trim(), amount, externalReference, createdOnUtc);
    }

    public PayoutItem CreateRejected(
        Guid tenantId,
        Guid batchId,
        Guid accountId,
        int lineNumber,
        string? recipientIdentifier,
        Money amount,
        string? externalReference,
        string failureCode,
        string failureReason,
        DateTime createdOnUtc)
    {
        var item = Build(tenantId, batchId, accountId, lineNumber, recipientIdentifier?.Trim() ?? string.Empty, amount, externalReference, createdOnUtc);

        // Pending → Failed through the entity, so the failure-code rules live in one place.
        PayoutItemStateService.MarkFailed(item, failureCode, failureReason, createdOnUtc);
        return item;
    }

    /// <summary>Shared by both kinds of row: checks the ids and computes the deterministic item id (§5.2).</summary>
    private static PayoutItem Build(
        Guid tenantId,
        Guid batchId,
        Guid accountId,
        int lineNumber,
        string recipientIdentifier,
        Money amount,
        string? externalReference,
        DateTime createdOnUtc)
    {
        if (tenantId == Guid.Empty || batchId == Guid.Empty || accountId == Guid.Empty)
        {
            throw new DomainException("Tenant, batch and account ids are required.");
        }

        if (lineNumber < 1)
        {
            throw new DomainException("Line number is 1-based.");
        }

        return new PayoutItem
        {
            Id = DeterministicId.ForPayoutItem(batchId, lineNumber),
            TenantId = tenantId,
            BatchId = batchId,
            AccountId = accountId,
            LineNumber = lineNumber,
            RecipientIdentifier = recipientIdentifier,
            Amount = amount.Amount,
            Currency = amount.Currency,
            ExternalReference = string.IsNullOrWhiteSpace(externalReference) ? null : externalReference.Trim(),
            Status = PayoutStatus.Pending,
            CreatedOnUtc = createdOnUtc,
            UpdatedOnUtc = createdOnUtc,
        };
    }
}
