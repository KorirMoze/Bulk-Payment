namespace PayRail.Application.Ingestion;

/// <summary>Streams rows without buffering the file (§5.1).</summary>
public interface IBulkPayoutStreamReader
{
    IAsyncEnumerable<BulkPayoutCsvRow> StreamRowsAsync(Stream stream, CancellationToken cancellationToken);
}
