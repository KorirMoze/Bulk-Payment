using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using PayRail.Api.Contracts.PayoutBatches;

namespace PayRail.Api.OpenApi;

/// <summary>
/// Which status codes each kind of action documents, so controllers don't repeat <c>[ProducesResponseType]</c> lines.
/// Applied with <c>[ApiConventionType(typeof(PayRailApiConventions))]</c> on each controller.
/// <para>
/// An action matches a convention by its <b>name prefix</b> (<c>GetLedgerSummary</c> matches <c>Get</c>), then by its
/// parameters: an <c>…Id</c> parameter means the resource may be missing (404), a <c>request</c> parameter means the
/// query string or body is validated (400). The first matching method below wins, so the specific overloads come
/// before the general ones. <c>typeof(void)</c> on a 200 means "the action's return type"; the content type keeps
/// success bodies documented as JSON only.
/// </para>
/// <para>
/// These only document responses. The codes themselves come from the shared exception handler and middleware:
/// 400 validation, 401 missing credentials or bad webhook signature, 403 the caller's roles do not allow it, 404 not in
/// this tenant, 409 conflict, 422 domain rule.
/// An action with any <c>[ProducesResponseType]</c> or <c>[Produces]</c> of its own ignores these conventions.
/// </para>
/// </summary>
public static class PayRailApiConventions
{
    private const string Json = "application/json";
    private const string Problem = "application/problem+json";
    private const string Csv = "text/csv";

    /// <summary>Read one resource (or part of one) by id: <c>Get(batchId)</c>, <c>GetStatusHistory(batchId)</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, Json)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, Problem)]
    public static void Get(
        [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Suffix), ApiConventionTypeMatch(ApiConventionTypeMatchBehavior.Any)] Guid id,
        params object[] rest)
    {
    }

    /// <summary>Read a computed result from validated query values: <c>GetSummary(request)</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, Json)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    public static void Get(
        [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Exact), ApiConventionTypeMatch(ApiConventionTypeMatchBehavior.Any)] object request,
        params object[] rest)
    {
    }

    /// <summary>List the children of one resource, filtered: <c>ListItems(batchId, request)</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, Json)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, Problem)]
    public static void List(
        [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Suffix), ApiConventionTypeMatch(ApiConventionTypeMatchBehavior.Any)] Guid id,
        params object[] rest)
    {
    }

    /// <summary>List with validated filters and paging: <c>List(request)</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, Json)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    public static void List(
        [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Exact), ApiConventionTypeMatch(ApiConventionTypeMatchBehavior.Any)] object request,
        params object[] rest)
    {
    }

    /// <summary>List everything the tenant has, no inputs: <c>List()</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, Json)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    public static void List(params object[] rest)
    {
    }

    /// <summary>
    /// Submit a batch from JSON rows (idempotent): <c>Create(request)</c>. 409 = same key still in progress. The 202 body
    /// type is named here because ASP.NET Core only takes it from the return type for 200 and 201.
    /// </summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(PayoutBatchAcceptedResponse), StatusCodes.Status202Accepted, Json)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity, Problem)]
    public static void Create(params object[] rest)
    {
    }

    /// <summary>Submit a batch from an uploaded file (idempotent): <c>Upload(request)</c>. Same responses as <see cref="Create"/>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(PayoutBatchAcceptedResponse), StatusCodes.Status202Accepted, Json)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity, Problem)]
    public static void Upload(params object[] rest)
    {
    }

    /// <summary>Download one resource's rows as CSV: <c>ExportItems(batchId, request)</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, Csv)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, Problem)]
    public static void Export(params object[] rest)
    {
    }

    /// <summary>Download a fixed CSV file: <c>Template()</c>.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, Csv)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    public static void Template(params object[] rest)
    {
    }

    /// <summary>Accept a signed provider callback: <c>Handle(providerCode, request)</c>. 401 = bad or stale signature.</summary>
    [ApiConventionNameMatch(ApiConventionNameMatchBehavior.Prefix)]
    [ProducesResponseType(typeof(void), StatusCodes.Status200OK, Json)]
    [ProducesResponseType(typeof(HttpValidationProblemDetails), StatusCodes.Status400BadRequest, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, Problem)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, Problem)]
    public static void Handle(params object[] rest)
    {
    }
}
