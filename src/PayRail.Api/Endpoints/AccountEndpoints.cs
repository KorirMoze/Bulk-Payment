using PayRail.Api.Contracts.Accounts;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Queries;

namespace PayRail.Api.Endpoints;

internal static class AccountEndpoints
{
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/accounts/{accountId:guid}", GetAsync)
            .WithTags("Accounts")
            .Produces<FundingAccountResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return api;
    }

    private static async Task<FundingAccountResponse> GetAsync(
        Guid accountId,
        IQueryHandler<GetFundingAccountQuery, FundingAccountView> handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(new GetFundingAccountQuery(accountId), cancellationToken)).ToResponse();
}
