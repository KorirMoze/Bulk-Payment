using PayRail.Application.Queries;

namespace PayRail.Api.Contracts.Accounts;

public sealed record FundingAccountResponse(Guid Id, string Currency, decimal AvailableBalance, decimal ReservedBalance);

internal static class AccountMappings
{
    public static FundingAccountResponse ToResponse(this FundingAccountView view) =>
        new(view.Id, view.Currency, view.AvailableBalance, view.ReservedBalance);
}
