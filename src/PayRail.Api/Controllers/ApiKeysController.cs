using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Identity;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Identity.ApiKeys;

namespace PayRail.Api.Controllers;

/// <summary>Keys for machine clients. Admin only (ManageApiKeys); every change is written to the audit log.</summary>
[ApiController]
[Route("api/v1/api-keys")]
[Tags("API keys")]
[Produces("application/json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden, "application/problem+json")]
public sealed class ApiKeysController(
    IQueryHandler<ListApiKeysQuery, IReadOnlyList<ApiKeyView>> listHandler,
    ICommandHandler<CreateApiKeyCommand, CreatedApiKey> createHandler,
    ICommandHandler<RevokeApiKeyCommand, ApiKeyView> revokeHandler) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ApiKeyResponse>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<ApiKeyResponse>> List(CancellationToken cancellationToken) =>
        (await listHandler.HandleAsync(new ListApiKeysQuery(), cancellationToken)).ToResponse();

    /// <summary>Issue a key. The key is in this response only.</summary>
    [HttpPost]
    [Consumes("application/json")]
    [ProducesResponseType<CreatedApiKeyResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<CreatedApiKeyResponse>> Create(CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        var created = (await createHandler.HandleAsync(request.ToCommand(), cancellationToken)).ToResponse();
        return Created($"/api/v1/api-keys/{created.ApiKey.Id}", created);
    }

    /// <summary>Revoke a key for good.</summary>
    [HttpPost("{apiKeyId:guid}/revoke")]
    [ProducesResponseType<ApiKeyResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ApiKeyResponse> Revoke(Guid apiKeyId, CancellationToken cancellationToken) =>
        (await revokeHandler.HandleAsync(new RevokeApiKeyCommand(apiKeyId), cancellationToken)).ToResponse();
}
