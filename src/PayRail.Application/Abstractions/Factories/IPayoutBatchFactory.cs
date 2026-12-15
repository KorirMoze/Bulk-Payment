using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>Creates payout batches in <c>Uploaded</c>. Implemented by <c>PayoutBatchFactory</c> in PayRail.Infrastructure.</summary>
public interface IPayoutBatchFactory
{
    PayoutBatch Create(
        Guid id,
        Guid tenantId,
        Guid sourceAccountId,
        string accountCurrency,
        string fileName,
        string storageKey,
        string currency,
        int chunkSize,
        Guid correlationId,
        DateTime createdOnUtc);
}
