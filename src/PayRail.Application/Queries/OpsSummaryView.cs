namespace PayRail.Application.Queries;

/// <summary>Tenant-wide figures for a period, one entry per currency (amounts in different currencies never add up).</summary>
public sealed record OpsSummaryView(DateTime FromUtc, DateTime ToUtc, IReadOnlyList<CurrencyOpsSummaryView> Currencies);
