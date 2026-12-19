using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.Mvc;
using PayRail.Api.Contracts.Webhooks;
using PayRail.Api.OpenApi;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Webhooks;

namespace PayRail.Api.Controllers;

/// <summary>
/// Provider callbacks (§4.3). Authenticated by HMAC signature (<see cref="RequireWebhookSignatureAttribute"/>), not by
/// API key, and run in system scope. The handler only records an inbox row and stages an event.
/// </summary>
[ApiController]
[ApiConventionType(typeof(PayRailApiConventions))]
[Route("api/v1/webhooks/providers")]
[Tags("Webhooks")]
public sealed class ProviderWebhooksController(ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome> handler) : ControllerBase
{
    [HttpPost("{providerCode}")]
    [RequireWebhookSignature]
    [Consumes("application/json")]
    public async Task<ProviderWebhookResponse> Handle(string providerCode, ProviderWebhookRequest request, CancellationToken cancellationToken) =>
        (await handler.HandleAsync(request.ToCommand(providerCode), cancellationToken)).ToResponse();
}
