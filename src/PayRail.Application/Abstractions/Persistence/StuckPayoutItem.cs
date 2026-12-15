using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public sealed record StuckPayoutItem(Guid Id, Guid TenantId, Guid BatchId, DateTime UpdatedOnUtc, string? ProviderReference);
