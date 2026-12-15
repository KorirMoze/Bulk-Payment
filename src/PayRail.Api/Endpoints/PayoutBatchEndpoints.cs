using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Batches.Create;
using PayRail.Application.Common;
using PayRail.Application.Queries;
using PayRail.Domain.Payouts;

namespace PayRail.Api.Endpoints;

/// <summary>Thin endpoints: read headers/route/DTO, hand straight to a handler (§7.1).</summary>
internal static class PayoutBatchEndpoints
{
    public const int MaxJsonItems = 10_000;
    public const long MaxUploadBytes = 200L * 1024 * 1024;

    public static RouteGroupBuilder MapPayoutBatchEndpoints(this RouteGroupBuilder api)
    {
        var batches = api.MapGroup("/payout-batches").WithTags("Payout batches");

        batches.MapPost("/", CreateAsync)
            .RequireIdempotencyKey()
            .Produces<PayoutBatchAcceptedResponse>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        batches.MapPost("/upload", UploadAsync)
            .RequireIdempotencyKey()
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxUploadBytes))
            .Produces<PayoutBatchAcceptedResponse>(StatusCodes.Status202Accepted)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        batches.MapGet("/{batchId:guid}", GetAsync)
            .Produces<PayoutBatchView>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        batches.MapGet("/{batchId:guid}/items", ListItemsAsync)
            .Produces<Page<PayoutItemView>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> CreateAsync(
        CreatePayoutBatchRequest request,
        HttpContext http,
        ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult> handler,
        CancellationToken cancellationToken)
    {
        if (request.Items is not { Count: > 0 and <= MaxJsonItems })
        {
            throw new RequestValidationException("items", $"Between 1 and {MaxJsonItems} items are required; use /upload for larger files.");
        }

        await using var csv = PayoutCsvWriter.Write(
            request.Items.Select(i => new PayoutRowInput(i.RecipientIdentifier, i.Amount, i.ExternalReference, i.RecipientName)).ToList(),
            request.Currency ?? string.Empty);

        var result = await handler.HandleAsync(
            new CreatePayoutBatchCommand(request.SourceAccountId, request.Currency ?? string.Empty, request.FileName ?? "api-request.csv", request.ChunkSize, csv, IdempotencyKey(http), CorrelationIdMiddleware.Get(http)),
            cancellationToken);
        return Accepted(result);
    }

    private static async Task<IResult> UploadAsync(
        IFormFile? file,
        [FromForm] Guid sourceAccountId,
        [FromForm] string? currency,
        [FromForm] int? chunkSize,
        HttpContext http,
        ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult> handler,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            throw new RequestValidationException("file", "A non-empty CSV file is required.");
        }

        await using var content = file.OpenReadStream();
        var result = await handler.HandleAsync(
            new CreatePayoutBatchCommand(sourceAccountId, currency ?? string.Empty, Path.GetFileName(file.FileName), chunkSize, content, IdempotencyKey(http), CorrelationIdMiddleware.Get(http)),
            cancellationToken);
        return Accepted(result);
    }

    private static Task<PayoutBatchView> GetAsync(Guid batchId, IQueryHandler<GetPayoutBatchQuery, PayoutBatchView> handler, CancellationToken cancellationToken) =>
        handler.HandleAsync(new GetPayoutBatchQuery(batchId), cancellationToken);

    private static Task<Page<PayoutItemView>> ListItemsAsync(
        Guid batchId,
        PayoutStatus? status,
        int? afterLine,
        int? take,
        IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>> handler,
        CancellationToken cancellationToken) =>
        handler.HandleAsync(new ListPayoutItemsQuery(batchId, status, afterLine ?? 0, take ?? 100), cancellationToken);

    private static IResult Accepted(CreatePayoutBatchResult result)
    {
        var url = $"/api/v1/payout-batches/{result.BatchId}";
        return Results.Accepted(url, new PayoutBatchAcceptedResponse(result.BatchId, result.Status, result.CreatedOnUtc, url));
    }

    private static string IdempotencyKey(HttpContext http) => http.Request.Headers["Idempotency-Key"].ToString();
}
