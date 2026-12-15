using PayRail.Application.Common;
using PayRail.Application.Webhooks;

namespace PayRail.Api.Contracts.Webhooks;

/// <summary>
/// Canonical provider callback (HMAC-signed). <see cref="Reference"/> is the payout id sent as the provider
/// idempotency key. TODO(decision): replace with per-provider payload schemas once confirmed.
/// </summary>
public sealed record ProviderWebhookRequest(
    string? EventId,
    string? Reference,
    string? Status,
    string? ProviderReference,
    string? ErrorCode,
    string? ErrorMessage);

/// <summary>What the webhook did: <c>Staged</c>, <c>Duplicate</c>, ...</summary>
public sealed record ProviderWebhookResponse(string Outcome);

internal static class ProviderWebhookMappings
{
    public static ProviderWebhookCommand ToCommand(this ProviderWebhookRequest request, string providerCode)
    {
        if (!Guid.TryParse(request.Reference, out var payoutItemId) || string.IsNullOrWhiteSpace(request.EventId) || string.IsNullOrWhiteSpace(request.Status))
        {
            throw new RequestValidationException("reference", "eventId, reference (payout id) and status are required.");
        }

        return new ProviderWebhookCommand(providerCode, request.EventId, payoutItemId, request.Status, request.ProviderReference, request.ErrorCode, request.ErrorMessage);
    }

    public static ProviderWebhookResponse ToResponse(this ProviderWebhookOutcome outcome) => new(outcome.ToString());
}
