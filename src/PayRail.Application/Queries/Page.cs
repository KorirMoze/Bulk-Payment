using PayRail.Domain.Payouts;

namespace PayRail.Application.Queries;

public sealed record Page<T>(IReadOnlyList<T> Items, int? NextAfterLine);
