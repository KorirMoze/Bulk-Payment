using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Contracts;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;

namespace PayRail.Application.Payouts;

/// <summary>Terminal rejection: <c>MarkFailed</c>, <c>ReleaseReservedFunds</c>, <c>CompensationCredit</c> entry (§4.2).</summary>
public sealed class PayoutCompensationConsumer(
    IPayoutItemRepository items,
    IFundingAccountRepository accounts,
    ILedgerEntryRepository ledger,
    ILedgerEntryFactory ledgerFactory,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<PayoutCompensationConsumer> logger) : IIntegrationEventConsumer<PayoutItemFailedEvent>
{
    public const string ConsumerName = nameof(PayoutCompensationConsumer);

    public Task ConsumeAsync(PayoutItemFailedEvent integrationEvent, CancellationToken cancellationToken) =>
        ConcurrencyRetry.ExecuteAsync(unitOfWork, logger, ConsumerName, ct => HandleAsync(integrationEvent, ct), cancellationToken);

    private async Task HandleAsync(PayoutItemFailedEvent e, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        inbox.Add(e.EventId, ConsumerName, e.TenantId);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            logger.LogInformation("Duplicate {EventType} {EventId}; already handled", nameof(PayoutItemFailedEvent), e.EventId);
            return;
        }

        var item = await items.GetAsync(e.PayoutItemId, cancellationToken)
            ?? throw new InvalidOperationException($"Payout item {e.PayoutItemId} does not exist.");

        switch (item.Status)
        {
            case PayoutStatus.Failed:
                logger.LogInformation("Payout {PayoutItemId} already failed", item.Id);
                await transaction.CommitAsync(cancellationToken);
                return;
            case PayoutStatus.Succeeded:
                logger.LogCritical(
                    "ALERT: failure reported for payout {PayoutItemId} that already settled; funds NOT released, manual review required",
                    item.Id);
                throw new PayoutStateConflictException($"Payout {item.Id} is Succeeded locally but a failure was reported.");
        }

        var account = await accounts.GetAsync(item.AccountId, cancellationToken)
            ?? throw new InvalidOperationException($"Funding account {item.AccountId} does not exist.");
        var now = timeProvider.GetUtcNow().UtcDateTime;

        PayoutItemStateService.MarkFailed(item, e.FailureCode, e.FailureReason, now);
        FundingAccountService.ReleaseReservedFunds(account, item.Amount);
        ledger.Add(ledgerFactory.Record(account, LedgerEntryType.CompensationCredit, item.Amount, item.Id, $"Released: {e.FailureCode}", now));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        unitOfWork.ClearChanges();
    }
}
