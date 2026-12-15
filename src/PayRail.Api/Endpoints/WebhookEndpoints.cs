using IdempotentShield.AspNetCore;
using PayRail.Api.Contracts.Webhooks;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Webhooks;

namespace PayRail.Api.Endpoints;

internal static class WebhookEndpoints
{
    public static RouteGroupBuilder MapWebhookEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/webhooks/providers/{providerCode}", HandleAsync)
            .RequireWebhookSignature()
            .WithTags("Webhooks")
            .Produces<ProviderWebhookResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return api;
    }

    private static async Task<ProviderWebhookResponse> HandleAsync(
        string providerCode,
        ProviderWebhookRequest request,
        ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome> handler,
        CancellationToken cancellationToken) =>
        (await handler.HandleAsync(request.ToCommand(providerCode), cancellationToken)).ToResponse();
}
