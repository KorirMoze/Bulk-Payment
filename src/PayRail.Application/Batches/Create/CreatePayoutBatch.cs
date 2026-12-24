using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Storage;
using PayRail.Application.Abstractions.Tenancy;
using PayRail.Application.Common;
using PayRail.Application.Identity;
using PayRail.Application.Ingestion;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;

namespace PayRail.Application.Batches.Create;

/// <summary>
/// Creates a batch from a CSV stream (an upload, or JSON rows rendered as canonical CSV).
/// <see cref="IdempotencyKey"/> also derives the batch id, so even if the edge idempotency store lost its state a
/// retried request maps onto the same batch (defense in depth, §1.4).
/// </summary>
public sealed record CreatePayoutBatchCommand(
    Guid SourceAccountId,
    string Currency,
    string FileName,
    int? ChunkSize,
    Stream Content,
    string IdempotencyKey,
    Guid CorrelationId);

public sealed record CreatePayoutBatchResult(Guid BatchId, BatchStatus Status, DateTime CreatedOnUtc, bool AlreadyExisted);

public sealed class CreatePayoutBatchHandler(
    ITenantContext tenant,
    IPermissionChecker permissions,
    IFundingAccountRepository accounts,
    IPayoutBatchRepository batches,
    IPayoutBatchFactory batchFactory,
    IPayoutBatchStatusChangeRepository statusChanges,
    IPayoutBatchStatusChangeFactory statusChangeFactory,
    IUnitOfWork unitOfWork,
    IFileStorage storage,
    TimeProvider timeProvider,
    ILogger<CreatePayoutBatchHandler> logger) : ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult>
{
    public async Task<CreatePayoutBatchResult> HandleAsync(CreatePayoutBatchCommand command, CancellationToken cancellationToken)
    {
        if (!tenant.HasTenant)
        {
            throw new InvalidOperationException("Creating a batch requires a tenant scope.");
        }

        permissions.Demand(Permission.CreateBatches);

        Validate(command);
        var batchId = DeterministicId.Create($"{tenant.TenantId:D}:batch:{command.IdempotencyKey}");

        if (await batches.GetAsync(batchId, cancellationToken) is { } existing)
        {
            return new CreatePayoutBatchResult(existing.Id, existing.Status, existing.CreatedOnUtc, AlreadyExisted: true);
        }

        var account = await accounts.GetAsync(command.SourceAccountId, cancellationToken)
            ?? throw new NotFoundException("Funding account", command.SourceAccountId);

        if (command.Content.CanSeek)
        {
            await CsvPayoutStreamReader.ValidateHeaderAsync(command.Content, cancellationToken);
            command.Content.Position = 0;
        }

        // A unique file per attempt: a losing concurrent attempt can never overwrite the winner's file.
        var storageKey = $"{tenant.TenantId:N}/{batchId:N}/{Guid.NewGuid():N}.csv";
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var batch = batchFactory.Create(
            batchId,
            tenant.TenantId,
            account.Id,
            account.Currency,
            command.FileName,
            storageKey,
            command.Currency,
            command.ChunkSize ?? PayoutBatch.DefaultChunkSize,
            command.CorrelationId,
            now);

        await storage.SaveAsync(storageKey, command.Content, cancellationToken);
        batches.Add(batch);
        statusChanges.Add(statusChangeFactory.Record(batch, fromStatus: null, reason: null, now));
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            var winner = await batches.GetAsync(batchId, cancellationToken)
                ?? throw new InvalidOperationException($"Batch {batchId} conflicted but cannot be loaded.");
            return new CreatePayoutBatchResult(winner.Id, winner.Status, winner.CreatedOnUtc, AlreadyExisted: true);
        }

        logger.LogInformation("Batch {BatchId} created for account {AccountId} ({FileName})", batch.Id, account.Id, batch.FileName);
        return new CreatePayoutBatchResult(batch.Id, batch.Status, batch.CreatedOnUtc, AlreadyExisted: false);
    }

    private static void Validate(CreatePayoutBatchCommand command)
    {
        var errors = new Dictionary<string, string[]>();
        if (command.SourceAccountId == Guid.Empty)
        {
            errors["sourceAccountId"] = ["Source account id is required."];
        }

        if (!CurrencyRegistry.IsSupported(command.Currency))
        {
            errors["currency"] = [$"Currency must be one of: {string.Join(", ", CurrencyRegistry.SupportedCurrencies)}."];
        }

        if (command.ChunkSize is < 1 or > PayoutBatch.MaxChunkSize)
        {
            errors["chunkSize"] = [$"Chunk size must be between 1 and {PayoutBatch.MaxChunkSize}."];
        }

        if (string.IsNullOrWhiteSpace(command.FileName) || command.FileName.Length > 255)
        {
            errors["fileName"] = ["File name is required (max 255 characters)."];
        }

        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }
    }
}
