using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Accounts;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Queries;

namespace PayRail.Api.Controllers;

[ApiController]
[Route("api/v1/accounts")]
[Tags("Accounts")]
[Produces("application/json")]
public sealed class AccountsController(IQueryHandler<GetFundingAccountQuery, FundingAccountView> getHandler) : ControllerBase
{
    /// <summary>Available and reserved balances of a funding account.</summary>
    [HttpGet("{accountId:guid}")]
    [ProducesResponseType<FundingAccountResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<FundingAccountResponse> Get(Guid accountId, CancellationToken cancellationToken) =>
        (await getHandler.HandleAsync(new GetFundingAccountQuery(accountId), cancellationToken)).ToResponse();
}
