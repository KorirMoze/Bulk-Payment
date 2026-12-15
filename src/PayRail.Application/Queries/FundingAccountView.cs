using PayRail.Domain.Payouts;

namespace PayRail.Application.Queries;

public sealed record FundingAccountView(Guid Id, string Currency, decimal AvailableBalance, decimal ReservedBalance);
