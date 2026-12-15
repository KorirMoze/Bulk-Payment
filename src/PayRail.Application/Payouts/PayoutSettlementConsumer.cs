using Microsoft.Extensions.Logging;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Application.Common;
using PayRail.Contracts;
using PayRail.Domain.Enums;
using PayRail.Domain.Services;

namespace PayRail.Application.Payouts;

/// <summary>Settlement confirmed: <c>MarkSucceeded</c>, <c>SettleReservedFunds</c>, <c>DisbursementSettlement</c> entry (§4.2).</summary>
public sealed class PayoutSettlementConsumer(
    IPayoutItemRepository items,
    IFundingAccountRepository accounts,
    ILedgerEntryRepository ledger,
    ILedgerEntryFactory ledgerFactory,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<PayoutSettlementConsumer> logger) : IIntegrationEventConsumer<PayoutItemSucceededEvent>
{
    public const string ConsumerName = nameof(PayoutSettlementConsumer);

    public Task ConsumeAsync(PayoutItemSucceededEvent integrationEvent, CancellationToken cancellationToken) =>
        ConcurrencyRetry.ExecuteAsync(unitOfWork, logger, ConsumerName, ct => HandleAsync(integrationEvent, ct), cancellationToken);

    private async Task HandleAsync(PayoutItemSucceededEvent e, CancellationToken cancellationToken)
    {
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        inbox.Add(e.EventId, ConsumerName, e.TenantId);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DuplicateKeyException)
        {
            logger.LogInformation("Duplicate {EventType} {EventId}; already handled", nameof(PayoutItemSucceededEvent), e.EventId);
            return;
        }

        var item = await items.GetAsync(e.PayoutItemId, cancellationToken)
            ?? throw new InvalidOperationException($"Payout item {e.PayoutItemId} does not exist.");

        switch (item.Status)
        {
            case PayoutStatus.Succeeded:
                logger.LogInformation("Payout {PayoutItemId} already settled", item.Id);
                await transaction.CommitAsync(cancellationToken);
                return;
            case PayoutStatus.Failed:
                logger.LogCritical(
                    "ALERT: provider reports success for payout {PayoutItemId} whose funds were already released ({FailureCode}); manual review required",
                    item.Id,
                    item.FailureCode);
                throw new PayoutStateConflictException($"Payout {item.Id} succeeded at the provider but is Failed locally.");
            case PayoutStatus.Pending:
                // Not yet marked Processing (Transaction A still in flight): let the broker redeliver.
                throw new InvalidOperationException($"Payout {item.Id} is still Pending; cannot settle yet.");
        }

        var account = await accounts.GetAsync(item.AccountId, cancellationToken)
            ?? throw new InvalidOperationException($"Funding account {item.AccountId} does not exist.");
        var now = timeProvider.GetUtcNow().UtcDateTime;

        PayoutItemStateService.MarkSucceeded(item, e.ProviderReference, now);
        FundingAccountService.SettleReservedFunds(account, item.Amount);
        ledger.Add(ledgerFactory.Record(account, LedgerEntryType.DisbursementSettlement, item.Amount, item.Id, $"Settled ref {e.ProviderReference}", now));

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        unitOfWork.ClearChanges();
    }
}
