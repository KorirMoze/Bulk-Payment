using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Common;
using PayRail.Domain.Entities;
using PayRail.Domain.Enums;
using PayRail.Domain.Exceptions;

namespace PayRail.Infrastructure.Factories;

public sealed class PayoutBatchFactory : IPayoutBatchFactory
{
    public PayoutBatch Create(
        Guid id,
        Guid tenantId,
        Guid sourceAccountId,
        string accountCurrency,
        string fileName,
        string storageKey,
        string currency,
        int chunkSize,
        Guid correlationId,
        DateTime createdOnUtc)
    {
        if (id == Guid.Empty || tenantId == Guid.Empty || sourceAccountId == Guid.Empty)
        {
            throw new DomainException("Batch, tenant and source account ids are required.");
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new DomainException("File name is required.");
        }

        if (string.IsNullOrWhiteSpace(storageKey))
        {
            throw new DomainException("Storage key is required.");
        }

        var normalized = CurrencyRegistry.Normalize(currency);
        if (!string.Equals(normalized, CurrencyRegistry.Normalize(accountCurrency), StringComparison.Ordinal))
        {
            throw new DomainException($"Batch currency {normalized} must equal the source account currency {accountCurrency}.");
        }

        if (chunkSize is < 1 or > PayoutBatch.MaxChunkSize)
        {
            throw new DomainException($"Chunk size must be between 1 and {PayoutBatch.MaxChunkSize}.");
        }

        if (createdOnUtc.Kind != DateTimeKind.Utc)
        {
            throw new DomainException("CreatedOnUtc must be a UTC timestamp.");
        }

        return new PayoutBatch
        {
            Id = id,
            TenantId = tenantId,
            SourceAccountId = sourceAccountId,
            CorrelationId = correlationId == Guid.Empty ? id : correlationId,
            FileName = fileName.Trim(),
            StorageKey = storageKey,
            Currency = normalized,
            ChunkSize = chunkSize,
            Status = BatchStatus.Uploaded,
            CreatedOnUtc = createdOnUtc,
        };
    }
}
