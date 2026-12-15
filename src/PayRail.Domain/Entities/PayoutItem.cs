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
/// </summary>
public sealed class PayoutItem : ITenantOwned
{
    public const int MaxFailureReasonLength = 500;

    private decimal _amount;
    private string _currency;

    private PayoutItem()
    {
        RecipientIdentifier = string.Empty;
        _currency = string.Empty;
    }

    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public Guid BatchId { get; init; }

    /// <summary>Denormalized from the batch so consumers can load the account without touching the batch row.</summary>
    public Guid AccountId { get; init; }

    /// <summary>1-based data-row index (header excluded).</summary>
    public int LineNumber { get; init; }

    public string RecipientIdentifier { get; init; }

    public Money Amount => new(_amount, _currency);

    public string? ExternalReference { get; private set; }

    public string? ProviderReference { get; private set; }

    public string? FailureCode { get; private set; }

    public string? FailureReason { get; private set; }

    public PayoutStatus Status { get; private set; }

    public DateTime CreatedOnUtc { get; init; }

    public DateTime UpdatedOnUtc { get; private set; }

    public uint Version { get; private set; }

    /// <summary>A valid row whose funds are being reserved in the same transaction.</summary>
    public static PayoutItem CreatePending(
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

        var item = CreateCore(tenantId, batchId, accountId, lineNumber, recipientIdentifier.Trim(), amount, externalReference, createdOnUtc);
        item.Status = PayoutStatus.Pending;
        return item;
    }

    /// <summary>A row rejected during ingestion (malformed, insufficient funds, ...): Failed, nothing reserved.</summary>
    public static PayoutItem CreateRejected(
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
        var item = CreateCore(tenantId, batchId, accountId, lineNumber, recipientIdentifier?.Trim() ?? string.Empty, amount, externalReference, createdOnUtc);
        item.Status = PayoutStatus.Pending;
        item.MarkFailed(failureCode, failureReason, createdOnUtc);
        return item;
    }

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

    private static PayoutItem CreateCore(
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
            _amount = amount.Amount,
            _currency = amount.Currency,
            ExternalReference = string.IsNullOrWhiteSpace(externalReference) ? null : externalReference.Trim(),
            CreatedOnUtc = createdOnUtc,
            UpdatedOnUtc = createdOnUtc,
        };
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
