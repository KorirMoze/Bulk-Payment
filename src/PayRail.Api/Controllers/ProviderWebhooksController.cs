using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Webhooks;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Webhooks;

namespace PayRail.Api.Controllers;

/// <summary>
/// Provider callbacks (§4.3). Authenticated by HMAC signature (<see cref="RequireWebhookSignatureAttribute"/>), not by
/// API key, and run in system scope. The handler only records an inbox row and stages an event.
/// </summary>
[ApiController]
[Route("api/v1/webhooks/providers")]
[Tags("Webhooks")]
[Produces("application/json")]
public sealed class ProviderWebhooksController(ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome> handler) : ControllerBase
{
    [HttpPost("{providerCode}")]
    [RequireWebhookSignature]
    [Consumes("application/json")]
    [ProducesResponseType<ProviderWebhookResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HttpValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ProviderWebhookResponse> Handle(string providerCode, ProviderWebhookRequest request, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(request.ToCommand(providerCode), cancellationToken)).ToResponse();
}
