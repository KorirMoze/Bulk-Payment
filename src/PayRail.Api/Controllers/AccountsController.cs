using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Accounts;
using PayRail.Api.OpenApi;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Queries;

namespace PayRail.Api.Controllers;

[ApiController]
[ApiConventionType(typeof(PayRailApiConventions))]
[Route("api/v1/accounts")]
[Tags("Accounts")]
public sealed class AccountsController(
    IQueryHandler<GetFundingAccountQuery, FundingAccountView> getHandler,
    IQueryHandler<ListFundingAccountsQuery, IReadOnlyList<FundingAccountView>> listHandler) : ControllerBase
{
    /// <summary>The tenant's funding accounts with their balances.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<FundingAccountResponse>> List(CancellationToken cancellationToken) =>
        (await listHandler.HandleAsync(new ListFundingAccountsQuery(), cancellationToken)).ToResponse();

    /// <summary>Available and reserved balances of a funding account.</summary>
    [HttpGet("{accountId:guid}")]
    public async Task<FundingAccountResponse> Get(Guid accountId, CancellationToken cancellationToken) =>
        (await getHandler.HandleAsync(new GetFundingAccountQuery(accountId), cancellationToken)).ToResponse();
}
