using PayRail.Application.Batches.Create;
using PayRail.Application.Common;
using PayRail.Application.Queries;
using PayRail.Domain.Enums;

namespace PayRail.Api.Contracts.PayoutBatches;

/// <summary>Hand-written mapping between the HTTP contract and Application commands, queries and read models.</summary>
internal static class PayoutBatchMappings
{
    public const int DefaultPageSize = 100;

    public const int DefaultBatchPageSize = 20;

    public static IReadOnlyList<PayoutRowInput> ToRowInputs(this CreatePayoutBatchRequest request) =>
        request.Items?.Select(i => new PayoutRowInput(i.RecipientIdentifier, i.Amount, i.ExternalReference, i.RecipientName)).ToList() ?? [];

    public static CreatePayoutBatchCommand ToCommand(this CreatePayoutBatchRequest request, Stream csv, string idempotencyKey, Guid correlationId) =>
        new(request.SourceAccountId, request.Currency ?? string.Empty, request.FileName ?? "api-request.csv", request.ChunkSize, csv, idempotencyKey, correlationId);

    public static CreatePayoutBatchCommand ToCommand(this UploadPayoutBatchRequest request, Stream csv, string idempotencyKey, Guid correlationId) =>
        new(request.SourceAccountId, request.Currency ?? string.Empty, Path.GetFileName(request.File?.FileName ?? "upload.csv"), request.ChunkSize, csv, idempotencyKey, correlationId);

    public static ListPayoutItemsQuery ToQuery(this ListPayoutItemsRequest request, Guid batchId) =>
        new(batchId, ParseStatus(request.Status), request.AfterLine ?? 0, request.Take ?? DefaultPageSize);

    public static PayoutBatchAcceptedResponse ToAcceptedResponse(this CreatePayoutBatchResult result, string statusUrl) =>
        new(result.BatchId, result.Status.ToString(), result.CreatedOnUtc, statusUrl);

    public static PayoutBatchResponse ToResponse(this PayoutBatchView view) => new(
        view.Id,
        view.SourceAccountId,
        view.FileName,
        view.Currency,
        view.Status.ToString(),
        view.ChunkSize,
        view.ExpectedItemCount,
        view.TotalAmount,
        view.SucceededCount,
        view.FailedCount,
        view.CreatedOnUtc,
        view.CompletedOnUtc,
        view.ItemCounts.ToDictionary(c => c.Key.ToString(), c => c.Value, StringComparer.Ordinal),
        view.AmountsByStatus.ToDictionary(c => c.Key.ToString(), c => c.Value, StringComparer.Ordinal),
        view.ChunksImported,
        view.RowsImported);

    public static ListPayoutBatchesQuery ToQuery(this ListPayoutBatchesRequest request) =>
        new(request.SourceAccountId, ParseEnum<BatchStatus>(request.Status, "status"), request.PageToken, request.Take ?? DefaultBatchPageSize);

    public static ExportPayoutItemsQuery ToQuery(this ExportPayoutItemsRequest request, Guid batchId) =>
        new(batchId, ParseStatus(request.Status));

    public static PayoutBatchPageResponse ToResponse(this TokenPage<PayoutBatchSummaryView> page) => new(
        page.Items.Select(b => new PayoutBatchSummaryResponse(
            b.Id,
            b.SourceAccountId,
            b.FileName,
            b.Currency,
            b.Status.ToString(),
            b.ExpectedItemCount,
            b.TotalAmount,
            b.CreatedOnUtc,
            b.CompletedOnUtc,
            b.ItemCounts.ToDictionary(c => c.Key.ToString(), c => c.Value, StringComparer.Ordinal),
            b.ChunksImported,
            b.RowsImported)).ToList(),
        page.NextPageToken);

    public static PayoutBatchLedgerSummaryResponse ToResponse(this PayoutBatchLedgerSummaryView view) => new(
        view.BatchId,
        view.Currency,
        view.HoldCount,
        view.HoldAmount,
        view.SettlementCount,
        view.SettlementAmount,
        view.CompensationCount,
        view.CompensationAmount,
        view.ReservedAmount,
        view.InFlightAmount,
        view.Balanced);

    public static IReadOnlyList<PayoutBatchStatusChangeResponse> ToResponse(this IReadOnlyList<PayoutBatchStatusChangeView> changes) =>
        changes.Select(c => new PayoutBatchStatusChangeResponse(c.FromStatus?.ToString(), c.ToStatus.ToString(), c.Reason, c.OccurredOnUtc)).ToList();

    public static PayoutItemResponse ToResponse(this PayoutItemView view) => new(
        view.Id,
        view.LineNumber,
        view.RecipientIdentifier,
        view.Amount,
        view.Currency,
        view.ExternalReference,
        view.ProviderReference,
        view.Status.ToString(),
        view.FailureCode,
        view.FailureReason,
        view.UpdatedOnUtc);

    public static PayoutItemPageResponse ToResponse(this Page<PayoutItemView> page) =>
        new(page.Items.Select(i => i.ToResponse()).ToList(), page.NextAfterLine);

    private static PayoutStatus? ParseStatus(string? status) => ParseEnum<PayoutStatus>(status, "status");

    private static TEnum? ParseEnum<TEnum>(string? value, string field)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Names only: a number like "3" would otherwise parse as whatever member has that value.
        return !value.Any(char.IsDigit) && Enum.TryParse<TEnum>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new RequestValidationException(field, $"Unknown {field} '{value}'. Allowed: {string.Join(", ", Enum.GetNames<TEnum>())}.");
    }
}
