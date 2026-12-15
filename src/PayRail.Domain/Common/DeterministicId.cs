using System.Security.Cryptography;
using System.Text;

namespace PayRail.Domain.Common;

/// <summary>
/// Name-based identifiers (§5.2): first 16 bytes of SHA-256(UTF-8(key)) with RFC 9562 version-8
/// and variant bits set. The same key always yields the same <see cref="Guid"/>, which is what makes
/// re-running a crashed ingestion or redelivering a message idempotent.
/// </summary>
public static class DeterministicId
{
    public static Guid Create(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);

        Span<byte> bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80); // version 8
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 9562 variant (10xx)

        return new Guid(bytes, bigEndian: true);
    }

    public static Guid ForChunk(Guid batchId, int chunkIndex) => Create($"{batchId:D}:chunk:{chunkIndex}");

    public static Guid ForPayoutItem(Guid batchId, int lineNumber) => Create($"{batchId:D}:item:{lineNumber}");

    public static Guid ForPayoutRequested(Guid batchId, int lineNumber) =>
        Create($"{batchId:D}:item:{lineNumber}:payout-requested");

    public static Guid ForPayoutSucceeded(Guid payoutItemId) => Create($"{payoutItemId:D}:succeeded");

    public static Guid ForPayoutFailed(Guid payoutItemId) => Create($"{payoutItemId:D}:failed");

    /// <summary>One ledger entry per (item, entry type): a unique id guards against a double hold/settle/credit.</summary>
    public static Guid ForLedgerEntry(Guid payoutItemId, string entryType) => Create($"{payoutItemId:D}:ledger:{entryType}");
}
