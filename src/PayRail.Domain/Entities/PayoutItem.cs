using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// One payout line (§3.4). Its own aggregate, referencing its batch by id.
/// <code>
/// Pending → Processing → Succeeded | Failed
/// Pending → Failed (rejected before dispatch)
/// </code>
/// Created by <c>PayoutItemFactory</c> (PayRail.Infrastructure/Factories); status changes only through
/// <see cref="Services.PayoutItemStateService"/>. An unclear provider outcome leaves the item in
/// <see cref="PayoutStatus.Processing"/> for reconciliation.
/// </summary>
public sealed class PayoutItem : ITenantOwned
{
    public const int MaxFailureReasonLength = 500;

    internal PayoutItem()
    {
        RecipientIdentifier = string.Empty;
        Currency = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public Guid BatchId { get; internal init; }

    /// <summary>Denormalized from the batch so consumers can load the account without touching the batch row.</summary>
    public Guid AccountId { get; internal init; }

    /// <summary>1-based data-row index (header excluded).</summary>
    public int LineNumber { get; internal init; }

    public string RecipientIdentifier { get; internal init; }

    public decimal Amount { get; internal init; }

    public string Currency { get; internal init; }

    /// <summary><see cref="Amount"/> and <see cref="Currency"/> together, for the money rules. Not a column.</summary>
    public Money Money => new(Amount, Currency);

    public string? ExternalReference { get; internal set; }

    public string? ProviderReference { get; internal set; }

    public string? FailureCode { get; internal set; }

    public string? FailureReason { get; internal set; }

    public PayoutStatus Status { get; internal set; }

    public DateTime CreatedOnUtc { get; internal init; }

    public DateTime UpdatedOnUtc { get; internal set; }

    public uint Version { get; private set; }
}
