using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Ops;
using PayRail.Api.OpenApi;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Common;
using PayRail.Application.Queries;

namespace PayRail.Api.Controllers;

/// <summary>Read-only operations figures (§11.5.5).</summary>
[ApiController]
[ApiConventionType(typeof(PayRailApiConventions))]
[Route("api/v1/ops")]
[Tags("Operations")]
public sealed class OpsController(IQueryHandler<GetOpsSummaryQuery, OpsSummaryView> summaryHandler) : ControllerBase
{
    /// <summary>
    /// Paid out, released and failed payouts in [from, to), plus payouts awaiting the provider and current balances, per
    /// currency. Send the period in UTC, e.g. a calendar month in EAT converted to UTC.
    /// </summary>
    [HttpGet("summary")]
    public async Task<OpsSummaryResponse> GetSummary([FromQuery] OpsSummaryRequest request, CancellationToken cancellationToken)
    {
        if (request.From is not { } from || request.To is not { } to)
        {
            throw new RequestValidationException("from", "Both 'from' and 'to' are required (UTC, ISO 8601).");
        }

        return (await summaryHandler.HandleAsync(new GetOpsSummaryQuery(AsUtc(from), AsUtc(to)), cancellationToken)).ToResponse();
    }

    /// <summary>A value with an offset is converted; one without is taken as UTC (never as the server's local time).</summary>
    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
