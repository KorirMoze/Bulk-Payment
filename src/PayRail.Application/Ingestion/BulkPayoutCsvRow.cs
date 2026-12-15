using PayRail.Domain.Common;

namespace PayRail.Application.Ingestion;

/// <summary>
/// One parsed data row. <see cref="LineNumber"/> is the 1-based data-row index (header excluded).
/// A row with an <see cref="Error"/> becomes a payout item created directly as Failed (INVALID_ROW).
/// </summary>
public sealed record BulkPayoutCsvRow(
    int LineNumber,
    string? RecipientIdentifier,
    Money? Amount,
    string? ExternalReference,
    string? RecipientName,
    string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>Streams rows without buffering the file (§5.1).</summary>
public interface IBulkPayoutStreamReader
{
    IAsyncEnumerable<BulkPayoutCsvRow> StreamRowsAsync(Stream stream, CancellationToken cancellationToken);
}

/// <summary>The file as a whole cannot be read (missing header columns, runaway quoted field).</summary>
public sealed class InvalidPayoutFileException : Exception
{
    public InvalidPayoutFileException(string message)
        : base(message)
    {
    }

    public InvalidPayoutFileException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public InvalidPayoutFileException()
    {
    }
}
