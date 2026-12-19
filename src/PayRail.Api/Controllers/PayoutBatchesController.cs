using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.PayoutBatches;
using PayRail.Api.Middleware;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Batches.Create;
using PayRail.Application.Common;
using PayRail.Application.Queries;

namespace PayRail.Api.Controllers;

/// <summary>
/// Thin controller (§7.1): bind a contract DTO, map it to a command/query, call the handler, map the result back to a
/// response DTO. Application and Domain types never cross the HTTP boundary.
/// </summary>
[ApiController]
[Route("api/v1/payout-batches")]
[Tags("Payout batches")]
[Produces("application/json")]
public sealed class PayoutBatchesController(
    ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult> createHandler,
    IQueryHandler<GetPayoutBatchQuery, PayoutBatchView> getHandler,
    IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>> listItemsHandler,
    IQueryHandler<GetPayoutBatchStatusHistoryQuery, IReadOnlyList<PayoutBatchStatusChangeView>> statusHistoryHandler) : ControllerBase
{
    public const int MaxJsonItems = 10_000;
    public const long MaxUploadBytes = 200L * 1024 * 1024;

    /// <summary>Create a batch from up to 10,000 JSON rows.</summary>
    [HttpPost]
    [RequireIdempotencyKey]
    [Consumes("application/json")]
    [ProducesResponseType<PayoutBatchAcceptedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<AcceptedResult> Create(CreatePayoutBatchRequest request, CancellationToken cancellationToken)
    {
        if (request.Items is not { Count: > 0 and <= MaxJsonItems })
        {
            throw new RequestValidationException("items", $"Between 1 and {MaxJsonItems} items are required; use /upload for larger files.");
        }

        await using var csv = PayoutCsvWriter.Write(request.ToRowInputs(), request.Currency ?? string.Empty);
        var result = await createHandler.HandleAsync(request.ToCommand(csv, IdempotencyKey, CorrelationId), cancellationToken);
        return AcceptedBatch(result);
    }

    /// <summary>Create a batch from a CSV file (streamed, up to 200 MB).</summary>
    [HttpPost("upload")]
    [RequireIdempotencyKey]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes)]
    [ProducesResponseType<PayoutBatchAcceptedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<AcceptedResult> Upload([FromForm] UploadPayoutBatchRequest request, CancellationToken cancellationToken)
    {
        if (request.File is not { Length: > 0 } file)
        {
            throw new RequestValidationException("file", "A non-empty CSV file is required.");
        }

        await using var content = file.OpenReadStream();
        var result = await createHandler.HandleAsync(request.ToCommand(content, IdempotencyKey, CorrelationId), cancellationToken);
        return AcceptedBatch(result);
    }

    /// <summary>Batch status and item counts by status.</summary>
    [HttpGet("{batchId:guid}")]
    [ProducesResponseType<PayoutBatchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<PayoutBatchResponse> Get(Guid batchId, CancellationToken cancellationToken) =>
        (await getHandler.HandleAsync(new GetPayoutBatchQuery(batchId), cancellationToken)).ToResponse();

    /// <summary>The batch's status timeline, oldest first (one row per transition, with a short reason).</summary>
    [HttpGet("{batchId:guid}/status-history")]
    [ProducesResponseType<IReadOnlyList<PayoutBatchStatusChangeResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IReadOnlyList<PayoutBatchStatusChangeResponse>> GetStatusHistory(Guid batchId, CancellationToken cancellationToken) =>
        (await statusHistoryHandler.HandleAsync(new GetPayoutBatchStatusHistoryQuery(batchId), cancellationToken)).ToResponse();

    /// <summary>Keyset-paged items (recipients masked). Filter by status, continue with <c>afterLine</c>.</summary>
    [HttpGet("{batchId:guid}/items")]
    [ProducesResponseType<PayoutItemPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<PayoutItemPageResponse> ListItems(Guid batchId, [FromQuery] ListPayoutItemsRequest request, CancellationToken cancellationToken) =>
        (await listItemsHandler.HandleAsync(request.ToQuery(batchId), cancellationToken)).ToResponse();

    private string IdempotencyKey => Request.Headers["Idempotency-Key"].ToString();

    private Guid CorrelationId => CorrelationIdMiddleware.Get(HttpContext);

    /// <summary><c>202 Accepted</c> with a relative <c>Location</c> pointing at the batch status resource.</summary>
    private AcceptedResult AcceptedBatch(CreatePayoutBatchResult result)
    {
        var url = $"/api/v1/payout-batches/{result.BatchId}";
        return Accepted(url, result.ToAcceptedResponse(url));
    }
}
