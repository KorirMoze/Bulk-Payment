using PayRail.Domain.Entities;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>
/// Creates payout items with their deterministic id (§5.2). Implemented by <c>PayoutItemFactory</c> in
/// PayRail.Infrastructure.
/// </summary>
public interface IPayoutItemFactory
{
    /// <summary>A valid row whose funds are being reserved in the same transaction.</summary>
    PayoutItem CreatePending(
        Guid tenantId,
        Guid batchId,
        Guid accountId,
        int lineNumber,
        string recipientIdentifier,
        Money amount,
        string? externalReference,
        DateTime createdOnUtc);

    /// <summary>A row rejected during ingestion (malformed, insufficient funds, ...): Failed, nothing reserved.</summary>
    PayoutItem CreateRejected(
        Guid tenantId,
        Guid batchId,
        Guid accountId,
        int lineNumber,
        string? recipientIdentifier,
        Money amount,
        string? externalReference,
        string failureCode,
        string failureReason,
        DateTime createdOnUtc);
}
