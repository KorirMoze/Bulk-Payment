using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.PayoutBatches;
using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Batches.Create;
using PayRail.Application.Common;
using PayRail.Application.Queries;

namespace PayRail.Api.Endpoints;

/// <summary>
/// Thin endpoints (§7.1): bind a contract DTO, map it to a command/query, call the handler, map the result back
/// to a response DTO. Application and Domain types never cross the HTTP boundary.
/// </summary>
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
            .Produces<PayoutBatchResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        batches.MapGet("/{batchId:guid}/items", ListItemsAsync)
            .Produces<PayoutItemPageResponse>()
            .ProducesValidationProblem()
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

        await using var csv = PayoutCsvWriter.Write(request.ToRowInputs(), request.Currency ?? string.Empty);
        var result = await handler.HandleAsync(request.ToCommand(csv, IdempotencyKey(http), CorrelationIdMiddleware.Get(http)), cancellationToken);
        return Accepted(result);
    }

    private static async Task<IResult> UploadAsync(
        [AsParameters] UploadPayoutBatchRequest request,
        HttpContext http,
        ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult> handler,
        CancellationToken cancellationToken)
    {
        if (request.File is not { Length: > 0 } file)
        {
            throw new RequestValidationException("file", "A non-empty CSV file is required.");
        }

        await using var content = file.OpenReadStream();
        var result = await handler.HandleAsync(request.ToCommand(content, IdempotencyKey(http), CorrelationIdMiddleware.Get(http)), cancellationToken);
        return Accepted(result);
    }

    private static async Task<PayoutBatchResponse> GetAsync(
        Guid batchId,
        IQueryHandler<GetPayoutBatchQuery, PayoutBatchView> handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(new GetPayoutBatchQuery(batchId), cancellationToken)).ToResponse();

    private static async Task<PayoutItemPageResponse> ListItemsAsync(
        Guid batchId,
        [AsParameters] ListPayoutItemsRequest request,
        IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>> handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(request.ToQuery(batchId), cancellationToken)).ToResponse();

    private static IResult Accepted(CreatePayoutBatchResult result)
    {
        var url = $"/api/v1/payout-batches/{result.BatchId}";
        return Results.Accepted(url, result.ToAcceptedResponse(url));
    }

    private static string IdempotencyKey(HttpContext http) => http.Request.Headers["Idempotency-Key"].ToString();
}
