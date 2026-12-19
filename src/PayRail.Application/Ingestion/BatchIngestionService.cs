using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Abstractions.Storage;
using PayRail.Application.Common;
using PayRail.Contracts;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;
using PayRail.Domain.Services;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Ingestion;

public enum IngestionOutcome
{
    NotFound,
    NotIngestable,
    Completed,
}

/// <summary>
/// Streams a batch's file from byte 0 and commits it chunk by chunk (§5.3). Crash-safe and idempotent:
/// a committed chunk is recognized by its deterministic <see cref="BulkImportChunk"/> id and skipped, so a
/// rerun after a crash (or a concurrent second worker) converges on the same rows, balances, ledger entries
/// and outbox messages as one clean run.
/// <para>Must run in the batch's tenant scope.</para>
/// </summary>
public sealed class BatchIngestionService(
    IPayoutBatchRepository batches,
    IFundingAccountRepository accounts,
    IPayoutItemRepository items,
    IPayoutItemFactory itemFactory,
    IBulkImportChunkRepository chunks,
    IBulkImportChunkFactory chunkFactory,
    IPayoutBatchStatusChangeRepository statusChanges,
    IPayoutBatchStatusChangeFactory statusChangeFactory,
    ILedgerEntryRepository ledger,
    ILedgerEntryFactory ledgerFactory,
    IOutbox outbox,
    IUnitOfWork unitOfWork,
    IFileStorage storage,
    IBulkPayoutStreamReader reader,
    TimeProvider timeProvider,
    ILogger<BatchIngestionService> logger)
{
    /// <summary>The account row is shared with saga consumers, so chunk commits retry a little more patiently.</summary>
    private const int ChunkMaxAttempts = 5;

    public async Task<IngestionOutcome> IngestAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await batches.GetAsync(batchId, cancellationToken);
        if (batch is null)
        {
            return IngestionOutcome.NotFound;
        }

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["BatchId"] = batch.Id,
            ["TenantId"] = batch.TenantId,
            ["CorrelationId"] = batch.CorrelationId,
        });

        if (batch.Status == BatchStatus.Uploaded)
        {
            await ConcurrencyRetry.ExecuteAsync(unitOfWork, logger, "StartIngestion", async ct =>
            {
                var fresh = await batches.GetAsync(batchId, ct) ?? throw new InvalidOperationException($"Batch {batchId} disappeared.");
                if (fresh.Status == BatchStatus.Uploaded)
                {
                    PayoutBatchStateService.StartIngestion(fresh);
                    statusChanges.Add(statusChangeFactory.Record(fresh, BatchStatus.Uploaded, reason: null, timeProvider.GetUtcNow().UtcDateTime));
                    await unitOfWork.SaveChangesAsync(ct);
                }
            }, cancellationToken);
            unitOfWork.ClearChanges();
            batch = (await batches.GetAsync(batchId, cancellationToken))!;
        }

        if (batch.Status != BatchStatus.Ingesting)
        {
            logger.LogDebug("Batch is {Status}; nothing to ingest", batch.Status);
            return IngestionOutcome.NotIngestable;
        }

        var state = new RunState(await items.AnyWithFailureCodeAsync(batch.Id, FailureCodes.InsufficientFunds, cancellationToken));
        unitOfWork.ClearChanges();

        await using (var stream = await storage.OpenReadAsync(batch.StorageKey, cancellationToken))
        {
            var chunkIndex = 0;
            await foreach (var chunk in reader.StreamRowsAsync(stream, cancellationToken).Chunk(batch.ChunkSize).WithCancellation(cancellationToken))
            {
                await ProcessChunkAsync(batch, chunkIndex, chunk, state, cancellationToken);
                chunkIndex++;
            }
        }

        await CompleteAsync(batch.Id, cancellationToken);
        return IngestionOutcome.Completed;
    }

    private async Task ProcessChunkAsync(PayoutBatch batch, int chunkIndex, BulkPayoutCsvRow[] rows, RunState state, CancellationToken cancellationToken)
    {
        var chunkId = DeterministicId.ForChunk(batch.Id, chunkIndex);
        if (await chunks.ExistsAsync(chunkId, cancellationToken))
        {
            logger.LogInformation("Chunk {ChunkIndex} already committed; skipping", chunkIndex);
            state.ReplayReferences(rows);
            return;
        }

        try
        {
            var committed = await ConcurrencyRetry.ExecuteAsync(
                unitOfWork,
                logger,
                $"IngestChunk[{chunkIndex}]",
                ct => CommitChunkAsync(batch, chunkIndex, rows, state, ct),
                cancellationToken,
                ChunkMaxAttempts);
            state.Accept(committed);
            logger.LogInformation(
                "Chunk {ChunkIndex} committed: {Rows} rows, {Reserved} reserved",
                chunkIndex,
                rows.Length,
                committed.ReservedCount);
        }
        catch (DuplicateKeyException ex)
        {
            // Another worker (or an earlier run) committed this chunk first: idempotent no-op (§5.3).
            unitOfWork.ClearChanges();
            if (!await chunks.ExistsAsync(chunkId, cancellationToken))
            {
                throw;
            }

            logger.LogInformation(ex, "Chunk {ChunkIndex} was committed concurrently; treating as no-op", chunkIndex);
            state.ReplayReferences(rows);
        }
        finally
        {
            unitOfWork.ClearChanges();
        }
    }

    /// <summary>One transaction: reserve per valid row, items, holds, requested events, chunk marker.</summary>
    private async Task<ChunkResult> CommitChunkAsync(PayoutBatch batch, int chunkIndex, BulkPayoutCsvRow[] rows, RunState state, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var account = await accounts.GetAsync(batch.SourceAccountId, cancellationToken)
            ?? throw new DomainException($"Source account {batch.SourceAccountId} was not found.");

        // Work on copies: a rolled-back attempt must not leak decisions into the next one.
        var insufficient = state.InsufficientFunds;
        var seenReferences = new HashSet<string>(StringComparer.Ordinal);
        var reserved = Money.Zero(batch.Currency);
        var reservedCount = 0;

        foreach (var row in rows)
        {
            var reference = row.ExternalReference;
            var duplicateReference = reference is not null && (state.HasSeen(reference) || !seenReferences.Add(reference));
            var storedReference = duplicateReference ? null : reference;

            var item = Decide(batch, account, row, storedReference, duplicateReference, ref insufficient, now);
            items.Add(item);

            if (item.Status != PayoutStatus.Pending)
            {
                continue;
            }

            var amount = item.Money;
            FundingAccountService.ReserveFunds(account, amount);
            ledger.Add(ledgerFactory.Record(account, LedgerEntryType.ReservationHold, amount, item.Id, $"Hold for batch {batch.Id:N} line {row.LineNumber}", now));
            outbox.Add(new PayoutItemRequestedEvent(
                DeterministicId.ForPayoutRequested(batch.Id, row.LineNumber),
                batch.CorrelationId,
                now,
                batch.TenantId,
                item.Id,
                batch.Id,
                account.Id,
                amount.Amount,
                amount.Currency));
            reserved += amount;
            reservedCount++;
        }

        chunks.Add(chunkFactory.Create(batch.TenantId, batch.Id, chunkIndex, rows.Length, reservedCount, reserved, now));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ChunkResult(reservedCount, insufficient, seenReferences);
    }

    private PayoutItem Decide(
        PayoutBatch batch,
        FundingAccount account,
        BulkPayoutCsvRow row,
        string? storedReference,
        bool duplicateReference,
        ref bool insufficient,
        DateTime now)
    {
        PayoutItem Reject(string code, string reason) => itemFactory.CreateRejected(
            batch.TenantId, batch.Id, account.Id, row.LineNumber, row.RecipientIdentifier,
            row.Amount is { } a && a.Currency == batch.Currency ? a : Money.Zero(batch.Currency),
            storedReference, code, reason, now);

        if (!row.IsValid)
        {
            return Reject(FailureCodes.InvalidRow, row.Error!);
        }

        var amount = row.Amount!.Value;
        if (!string.Equals(amount.Currency, batch.Currency, StringComparison.Ordinal))
        {
            return Reject(FailureCodes.InvalidRow, $"Currency {amount.Currency} does not match batch currency {batch.Currency}.");
        }

        if (duplicateReference)
        {
            return Reject(FailureCodes.DuplicateExternalReference, $"External reference '{row.ExternalReference}' is used by an earlier row in this batch.");
        }

        // TODO(decision): insufficient funds partway through a file. Default (§10): stop reserving, fail every
        // remaining row with INSUFFICIENT_FUNDS, keep earlier reservations so they dispatch normally.
        // TODO(decision): reservation granularity (§10). The per-item alternative would fail only this row and keep
        // reserving later rows that still fit; that changes this branch and the RunState flag, nothing else.
        if (insufficient || !FundingAccountService.CanReserve(account, amount))
        {
            if (!insufficient)
            {
                logger.LogWarning("Insufficient funds at line {LineNumber}; failing the remaining rows", row.LineNumber);
            }

            insufficient = true;
            return Reject(FailureCodes.InsufficientFunds, $"Available balance was insufficient for {amount} when this row was ingested.");
        }

        return itemFactory.CreatePending(batch.TenantId, batch.Id, account.Id, row.LineNumber, row.RecipientIdentifier!, amount, storedReference, now);
    }

    private Task CompleteAsync(Guid batchId, CancellationToken cancellationToken) =>
        ConcurrencyRetry.ExecuteAsync(unitOfWork, logger, "CompleteIngestion", async ct =>
        {
            var batch = await batches.GetAsync(batchId, ct) ?? throw new InvalidOperationException($"Batch {batchId} disappeared.");
            if (batch.Status != BatchStatus.Ingesting)
            {
                return;
            }

            var totals = await chunks.GetTotalsAsync(batchId, ct);
            PayoutBatchStateService.CompleteIngestion(batch, totals.ItemCount, new Money(totals.ReservedAmount, batch.Currency));
            statusChanges.Add(statusChangeFactory.Record(
                batch,
                BatchStatus.Ingesting,
                FormattableString.Invariant($"{totals.ItemCount} items, {totals.ReservedItemCount} reserved, total {batch.Total}"),
                timeProvider.GetUtcNow().UtcDateTime));
            await unitOfWork.SaveChangesAsync(ct);
            logger.LogInformation(
                "Ingestion complete: {Items} items in {Chunks} chunks, {Reserved} reserved totalling {Total}",
                totals.ItemCount,
                totals.ChunkCount,
                totals.ReservedItemCount,
                batch.Total);
        }, cancellationToken);

    private sealed record ChunkResult(int ReservedCount, bool InsufficientFunds, HashSet<string> References);

    /// <summary>Decisions that span chunks; rebuilt deterministically on every run from byte 0.</summary>
    private sealed class RunState(bool insufficientFunds)
    {
        private readonly HashSet<string> _references = new(StringComparer.Ordinal);

        public bool InsufficientFunds { get; private set; } = insufficientFunds;

        public bool HasSeen(string reference) => _references.Contains(reference);

        public void Accept(ChunkResult result)
        {
            InsufficientFunds |= result.InsufficientFunds;
            _references.UnionWith(result.References);
        }

        /// <summary>A skipped chunk's references were claimed when it was committed.</summary>
        public void ReplayReferences(IEnumerable<BulkPayoutCsvRow> rows)
        {
            foreach (var row in rows)
            {
                if (row.ExternalReference is { } reference)
                {
                    _references.Add(reference);
                }
            }
        }
    }
}
