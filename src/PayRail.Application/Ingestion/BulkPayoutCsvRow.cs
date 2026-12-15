using PayRail.Domain.ValueObjects;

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
