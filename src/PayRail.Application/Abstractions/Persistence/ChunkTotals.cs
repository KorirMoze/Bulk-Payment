namespace PayRail.Application.Abstractions.Persistence;

public sealed record ChunkTotals(int ChunkCount, int ItemCount, int ReservedItemCount, decimal ReservedAmount);
