using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public sealed record ChunkTotals(int ChunkCount, int ItemCount, int ReservedItemCount, decimal ReservedAmount);
