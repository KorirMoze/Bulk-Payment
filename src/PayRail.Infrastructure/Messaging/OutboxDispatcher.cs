using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Infrastructure.Observability;
using PayRail.Infrastructure.Persistence;
using PayRail.Infrastructure.Persistence.Outbox;

namespace PayRail.Infrastructure.Messaging;

/// <summary>
/// Claims unprocessed outbox rows with <c>FOR UPDATE SKIP LOCKED</c> (so concurrent dispatchers never claim the
/// same row), publishes them, and records the outcome in the same transaction. Delivery is at-least-once.
/// Must run in system scope.
/// </summary>
internal sealed class OutboxDispatcher(
    PayRailDbContext db,
    IMessageBrokerPublisher publisher,
    TimeProvider timeProvider,
    IOptions<OutboxOptions> options,
    ILogger<OutboxDispatcher> logger)
{
    public async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        var batchSize = options.Value.BatchSize;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var messages = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE processed_on_utc IS NULL AND retry_count < {OutboxMessage.MaxRetries}
                ORDER BY occurred_on_utc
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        foreach (var message in messages)
        {
            try
            {
                await publisher.PublishAsync(
                    new OutboundMessage(message.Id, message.Type, message.Payload, message.CorrelationId, message.TenantId, message.OccurredOnUtc),
                    cancellationToken);
                message.ProcessedOnUtc = timeProvider.GetUtcNow().UtcDateTime;
                PayRailTelemetry.OutboxPublished.Add(1, new KeyValuePair<string, object?>("type", message.Type));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                message.RecordFailure($"{ex.GetType().FullName}: {ex.Message}");
                PayRailTelemetry.OutboxFailures.Add(1, new KeyValuePair<string, object?>("type", message.Type));
                if (message.RetryCount >= OutboxMessage.MaxRetries)
                {
                    PayRailTelemetry.OutboxDeadLettered.Add(1, new KeyValuePair<string, object?>("type", message.Type));
                    logger.LogCritical(ex, "ALERT: outbox message {MessageId} ({Type}) dead-lettered after {Retries} attempts", message.Id, message.Type, message.RetryCount);
                }
                else
                {
                    logger.LogWarning(ex, "Publishing outbox message {MessageId} ({Type}) failed (attempt {Retry})", message.Id, message.Type, message.RetryCount);
                }
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return messages.Count;
    }
}
