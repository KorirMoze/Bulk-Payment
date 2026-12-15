using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Queries;

namespace PayRail.Api.Endpoints;

internal static class AccountEndpoints
{
    public static RouteGroupBuilder MapAccountEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/accounts/{accountId:guid}", (Guid accountId, IQueryHandler<GetFundingAccountQuery, FundingAccountView> handler, CancellationToken ct) =>
                handler.HandleAsync(new GetFundingAccountQuery(accountId), ct))
            .WithTags("Accounts")
            .Produces<FundingAccountView>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        return api;
    }
}
