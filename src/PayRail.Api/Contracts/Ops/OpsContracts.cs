using PayRail.Application.Queries;

namespace PayRail.Api.Contracts.Ops;

/// <summary>Query string of <c>GET /api/v1/ops/summary</c>: the period [from, to) in UTC, at most 366 days.</summary>
public sealed record OpsSummaryRequest(DateTime? From, DateTime? To);

/// <summary>Tenant-wide figures for the period, one entry per currency.</summary>
public sealed record OpsSummaryResponse(DateTime FromUtc, DateTime ToUtc, IReadOnlyList<CurrencyOpsSummaryResponse> Currencies);

/// <summary>
/// Paid out and released come from the ledger in the period; failed counts payouts that failed in the period (invalid
/// rows included); processing and balances are current values.
/// </summary>
public sealed record CurrencyOpsSummaryResponse(
    string Currency,
    int PaidOutCount,
    decimal PaidOutAmount,
    int ReleasedCount,
    decimal ReleasedAmount,
    int FailedCount,
    int ProcessingCount,
    decimal AvailableBalance,
    decimal ReservedBalance);

internal static class OpsMappings
{
    public static OpsSummaryResponse ToResponse(this OpsSummaryView view) => new(
        view.FromUtc,
        view.ToUtc,
        view.Currencies.Select(c => new CurrencyOpsSummaryResponse(
            c.Currency, c.PaidOutCount, c.PaidOutAmount, c.ReleasedCount, c.ReleasedAmount,
            c.FailedCount, c.ProcessingCount, c.AvailableBalance, c.ReservedBalance)).ToList());
}
