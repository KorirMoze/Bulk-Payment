using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Extensions;

namespace PayRail.Domain.Services;

/// <summary>
/// The status rules for a <see cref="PayoutItem"/> (§3.4):
/// <code>
/// Pending → Processing → Succeeded | Failed
/// Pending → Failed (rejected before dispatch)
/// </code>
/// Nothing leaves Succeeded or Failed, and Pending → Succeeded is not allowed: a paid payout must never change again.
/// </summary>
public static class PayoutItemStateService
{
    /// <summary>Pending → Processing, committed before the provider is called.</summary>
    public static void MarkProcessing(PayoutItem item, DateTime at)
    {
        EnsureNotTerminal(item, nameof(PayoutStatus.Processing));
        if (item.Status != PayoutStatus.Pending)
        {
            throw new DomainException($"Invalid payout transition {item.Status} → {PayoutStatus.Processing}.");
        }

        item.Status = PayoutStatus.Processing;
        item.UpdatedOnUtc = at;
    }

    /// <summary>Records the provider's reference for an accepted (asynchronously settled) payout.</summary>
    public static void AttachProviderReference(PayoutItem item, string providerReference, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Status != PayoutStatus.Processing)
        {
            throw new DomainException($"A provider reference can only be attached while Processing (was {item.Status}).");
        }

        if (string.IsNullOrWhiteSpace(providerReference))
        {
            throw new DomainException("Provider reference is required.");
        }

        item.ProviderReference = providerReference;
        item.UpdatedOnUtc = at;
    }

    /// <summary>Processing → Succeeded once settlement is confirmed.</summary>
    public static void MarkSucceeded(PayoutItem item, string providerReference, DateTime at)
    {
        EnsureNotTerminal(item, nameof(PayoutStatus.Succeeded));
        if (item.Status != PayoutStatus.Processing)
        {
            throw new DomainException($"Invalid payout transition {item.Status} → {PayoutStatus.Succeeded}.");
        }

        if (string.IsNullOrWhiteSpace(providerReference))
        {
            throw new DomainException("Provider reference is required to mark a payout succeeded.");
        }

        item.ProviderReference = providerReference;
        item.Status = PayoutStatus.Succeeded;
        item.UpdatedOnUtc = at;
    }

    /// <summary>Processing → Failed (terminal provider rejection) or Pending → Failed (validation).</summary>
    public static void MarkFailed(PayoutItem item, string code, string reason, DateTime at)
    {
        EnsureNotTerminal(item, nameof(PayoutStatus.Failed));
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new DomainException("Failure code is required.");
        }

        item.FailureCode = code.Trim();
        item.FailureReason = Truncate(string.IsNullOrWhiteSpace(reason) ? code : reason.Trim(), PayoutItem.MaxFailureReasonLength);
        item.Status = PayoutStatus.Failed;
        item.UpdatedOnUtc = at;
    }

    private static void EnsureNotTerminal(PayoutItem item, string target)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Status.IsTerminal())
        {
            throw new DomainException($"Invalid payout transition {item.Status} → {target}: {item.Status} is terminal.");
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
