using PayRail.Domain.Common;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Extensions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// One payout line (§3.4). Its own aggregate, referencing its batch by id.
/// <code>
/// Pending → Processing → Succeeded | Failed
/// Pending → Failed (rejected before dispatch)
/// </code>
/// An unclear provider outcome leaves the item in <see cref="PayoutStatus.Processing"/> for reconciliation.
/// Created only by <c>PayoutItemFactory</c> (PayRail.Infrastructure/Factories).
/// </summary>
public sealed class PayoutItem : ITenantOwned
{
    public const int MaxFailureReasonLength = 500;

    private decimal _amount;
    private string _currency;

    internal PayoutItem()
    {
        RecipientIdentifier = string.Empty;
        _currency = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public Guid BatchId { get; internal init; }

    /// <summary>Denormalized from the batch so consumers can load the account without touching the batch row.</summary>
    public Guid AccountId { get; internal init; }

    /// <summary>1-based data-row index (header excluded).</summary>
    public int LineNumber { get; internal init; }

    public string RecipientIdentifier { get; internal init; }

    public Money Amount
    {
        get => new(_amount, _currency);
        internal init
        {
            _amount = value.Amount;
            _currency = value.Currency;
        }
    }

    public string? ExternalReference { get; internal set; }

    public string? ProviderReference { get; private set; }

    public string? FailureCode { get; private set; }

    public string? FailureReason { get; private set; }

    public PayoutStatus Status { get; internal set; }

    public DateTime CreatedOnUtc { get; internal init; }

    public DateTime UpdatedOnUtc { get; internal set; }

    public uint Version { get; private set; }

    /// <summary>Pending → Processing, committed before the provider is called.</summary>
    public void MarkProcessing(DateTime at)
    {
        EnsureNotTerminal(nameof(PayoutStatus.Processing));
        if (Status != PayoutStatus.Pending)
        {
            throw new DomainException($"Invalid payout transition {Status} → {PayoutStatus.Processing}.");
        }

        Status = PayoutStatus.Processing;
        UpdatedOnUtc = at;
    }

    /// <summary>Records the provider's reference for an accepted (asynchronously settled) payout.</summary>
    public void AttachProviderReference(string providerReference, DateTime at)
    {
        if (Status != PayoutStatus.Processing)
        {
            throw new DomainException($"A provider reference can only be attached while Processing (was {Status}).");
        }

        if (string.IsNullOrWhiteSpace(providerReference))
        {
            throw new DomainException("Provider reference is required.");
        }

        ProviderReference = providerReference;
        UpdatedOnUtc = at;
    }

    /// <summary>Processing → Succeeded once settlement is confirmed.</summary>
    public void MarkSucceeded(string providerReference, DateTime at)
    {
        EnsureNotTerminal(nameof(PayoutStatus.Succeeded));
        if (Status != PayoutStatus.Processing)
        {
            throw new DomainException($"Invalid payout transition {Status} → {PayoutStatus.Succeeded}.");
        }

        if (string.IsNullOrWhiteSpace(providerReference))
        {
            throw new DomainException("Provider reference is required to mark a payout succeeded.");
        }

        ProviderReference = providerReference;
        Status = PayoutStatus.Succeeded;
        UpdatedOnUtc = at;
    }

    /// <summary>Processing → Failed (terminal provider rejection) or Pending → Failed (validation).</summary>
    public void MarkFailed(string code, string reason, DateTime at)
    {
        EnsureNotTerminal(nameof(PayoutStatus.Failed));
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new DomainException("Failure code is required.");
        }

        FailureCode = code.Trim();
        FailureReason = Truncate(string.IsNullOrWhiteSpace(reason) ? code : reason.Trim(), MaxFailureReasonLength);
        Status = PayoutStatus.Failed;
        UpdatedOnUtc = at;
    }

    private void EnsureNotTerminal(string target)
    {
        if (Status.IsTerminal())
        {
            throw new DomainException($"Invalid payout transition {Status} → {target}: {Status} is terminal.");
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
