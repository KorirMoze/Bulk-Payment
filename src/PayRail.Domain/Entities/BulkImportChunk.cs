using PayRail.Domain.Common;

namespace PayRail.Domain.Entities;

/// <summary>
/// Marker row committed together with a chunk's items (§5.3). Its existence means the chunk is done:
/// a rerun skips it, and its deterministic id makes a concurrent duplicate fail on the primary key.
/// Created only by <c>BulkImportChunkFactory</c> (PayRail.Infrastructure/Factories).
/// </summary>
public sealed class BulkImportChunk : ITenantOwned
{
    internal BulkImportChunk()
    {
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public Guid BatchId { get; internal init; }

    public int ChunkIndex { get; internal init; }

    public int ItemCount { get; internal init; }

    public int ReservedItemCount { get; internal init; }

    public decimal ReservedAmount { get; internal init; }

    public DateTime ProcessedOnUtc { get; internal init; }
}
