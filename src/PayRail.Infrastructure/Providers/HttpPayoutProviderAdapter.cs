using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Polly.CircuitBreaker;
using Polly.Timeout;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Common;

namespace PayRail.Infrastructure.Providers;

public sealed class HttpProviderOptions
{
    public Uri? BaseUrl { get; set; }

    /// <summary>Bearer token. Never logged.</summary>
    public string? ApiToken { get; set; }

    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(45);

    public int MaxRetryAttempts { get; set; } = 3;

    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    public TimeSpan CircuitBreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    public double CircuitFailureRatio { get; set; } = 0.5;

    public int CircuitMinimumThroughput { get; set; } = 10;
}

/// <summary>
/// Base for JSON-over-HTTP rails. Sends <c>Idempotency-Key: {PayoutItem.Id}</c> on every disbursement, which is what
/// makes the resilience retries safe. Classification:
/// <list type="bullet">
/// <item>2xx with status settled / accepted / rejected → Settled / Accepted / TerminalRejection.</item>
/// <item>400, 404, 422 → TerminalRejection (the provider refused it; nothing was paid).</item>
/// <item>Everything else (401/403/409, 408/429/5xx after retries, timeouts, resets, open circuit) → Unknown.</item>
/// </list>
/// TODO(decision): provider payload schemas are not specified yet; this canonical JSON shape is a placeholder.
/// </summary>
public abstract class HttpPayoutProviderAdapter(HttpClient httpClient, ILogger logger) : IPayoutProviderAdapter
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public abstract string ProviderCode { get; }

    public async Task<DisbursementResult> DisburseAsync(DisbursementRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "payouts")
        {
            Content = JsonContent.Create(new ProviderPayoutRequest(
                request.PayoutItemId.ToString("N"),
                request.RecipientIdentifier,
                request.Amount.Amount,
                request.Amount.Currency,
                request.ExternalReference)),
        };
        message.Headers.Add(IdempotencyKeyHeader, request.PayoutItemId.ToString("D"));

        try
        {
            using var response = await httpClient.SendAsync(message, cancellationToken);
            var body = await TryReadAsync(response, cancellationToken);
            return Classify(response.StatusCode, body, request);
        }
        catch (Exception ex) when (IsUnclear(ex, cancellationToken))
        {
            logger.LogWarning(ex, "{Provider} disbursement for {PayoutItemId} has an unknown outcome", ProviderCode, request.PayoutItemId);
            return DisbursementResult.Unknown(ex.GetType().Name);
        }
    }

    public async Task<ProviderStatusResult> GetStatusAsync(Guid payoutItemId, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.GetAsync($"payouts/{payoutItemId:N}", cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new ProviderStatusResult(ProviderPayoutState.NotFound, null, null, null);
            }

            if (!response.IsSuccessStatusCode)
            {
                return ProviderStatusResult.Unknown($"HTTP {(int)response.StatusCode}");
            }

            var body = await TryReadAsync(response, cancellationToken);
            return body?.Status?.ToUpperInvariant() switch
            {
                "SUCCEEDED" or "SETTLED" or "COMPLETED" => new ProviderStatusResult(ProviderPayoutState.Succeeded, body.ProviderReference, null, null),
                "FAILED" or "REJECTED" or "REVERSED" => new ProviderStatusResult(ProviderPayoutState.Failed, body.ProviderReference, body.ErrorCode ?? "PROVIDER_FAILED", body.ErrorMessage ?? "Provider reports failure."),
                "PENDING" or "ACCEPTED" or "PROCESSING" => new ProviderStatusResult(ProviderPayoutState.Pending, body.ProviderReference, null, null),
                _ => ProviderStatusResult.Unknown($"Unrecognized status '{body?.Status}'"),
            };
        }
        catch (Exception ex) when (IsUnclear(ex, cancellationToken))
        {
            logger.LogWarning(ex, "{Provider} status query for {PayoutItemId} failed", ProviderCode, payoutItemId);
            return ProviderStatusResult.Unknown(ex.GetType().Name);
        }
    }

    private DisbursementResult Classify(HttpStatusCode statusCode, ProviderPayoutResponse? body, DisbursementRequest request)
    {
        var code = (int)statusCode;
        if (code is >= 200 and < 300)
        {
            return body?.Status?.ToUpperInvariant() switch
            {
                "SETTLED" or "SUCCEEDED" or "COMPLETED" when !string.IsNullOrWhiteSpace(body.ProviderReference) => DisbursementResult.Settled(body.ProviderReference!),
                "ACCEPTED" or "PENDING" or "PROCESSING" => DisbursementResult.Accepted(body.ProviderReference),
                "REJECTED" or "FAILED" => DisbursementResult.Rejected(body.ErrorCode ?? "PROVIDER_REJECTED", body.ErrorMessage ?? "Rejected by provider."),
                _ => DisbursementResult.Unknown($"2xx with unrecognized status '{body?.Status}'"),
            };
        }

        if (statusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
        {
            return DisbursementResult.Rejected(body?.ErrorCode ?? "PROVIDER_REJECTED", body?.ErrorMessage ?? $"Provider rejected the payout (HTTP {code}).");
        }

        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            logger.LogError("{Provider} rejected our credentials (HTTP {Status}); payout {PayoutItemId} for {Recipient} left Unknown", ProviderCode, code, request.PayoutItemId, PiiMask.Mask(request.RecipientIdentifier));
        }

        return DisbursementResult.Unknown($"HTTP {code}");
    }

    private static bool IsUnclear(Exception ex, CancellationToken cancellationToken) => ex switch
    {
        OperationCanceledException when cancellationToken.IsCancellationRequested => false,
        HttpRequestException or TimeoutRejectedException or BrokenCircuitException or OperationCanceledException or IOException => true,
        _ => false,
    };

    private static async Task<ProviderPayoutResponse?> TryReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return response.Content.Headers.ContentLength == 0
                ? null
                : await response.Content.ReadFromJsonAsync<ProviderPayoutResponse>(cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private sealed record ProviderPayoutRequest(
        [property: JsonPropertyName("reference")] string Reference,
        [property: JsonPropertyName("recipient")] string Recipient,
        [property: JsonPropertyName("amount")] decimal Amount,
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("narration")] string? Narration);

    private sealed record ProviderPayoutResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("providerReference")] string? ProviderReference,
        [property: JsonPropertyName("errorCode")] string? ErrorCode,
        [property: JsonPropertyName("errorMessage")] string? ErrorMessage);
}

public sealed class MobileMoneyAdapter(HttpClient httpClient, ILogger<MobileMoneyAdapter> logger) : HttpPayoutProviderAdapter(httpClient, logger)
{
    public const string Code = "mobile-money";

    public override string ProviderCode => Code;
}

public sealed class BankTransferAdapter(HttpClient httpClient, ILogger<BankTransferAdapter> logger) : HttpPayoutProviderAdapter(httpClient, logger)
{
    public const string Code = "bank-transfer";

    public override string ProviderCode => Code;
}
