namespace PayRail.Application.Queries;

/// <summary>
/// One currency's figures. Paid out and released come from <c>ledger_entries</c> in the period; failed counts items
/// that failed in the period (invalid rows included); processing and balances are current values.
/// </summary>
public sealed record CurrencyOpsSummaryView(
    string Currency,
    int PaidOutCount,
    decimal PaidOutAmount,
    int ReleasedCount,
    decimal ReleasedAmount,
    int FailedCount,
    int ProcessingCount,
    decimal AvailableBalance,
    decimal ReservedBalance);
