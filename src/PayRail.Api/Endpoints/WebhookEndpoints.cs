using IdempotentShield.AspNetCore;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Common;
using PayRail.Application.Webhooks;

namespace PayRail.Api.Endpoints;

internal static class WebhookEndpoints
{
    public static RouteGroupBuilder MapWebhookEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/webhooks/providers/{providerCode}", HandleAsync)
            .RequireWebhookSignature()
            .WithTags("Webhooks")
            .Produces(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);
        return api;
    }

    private static async Task<IResult> HandleAsync(
        string providerCode,
        ProviderWebhookRequest request,
        ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome> handler,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(request.Reference, out var payoutItemId) || string.IsNullOrWhiteSpace(request.EventId) || string.IsNullOrWhiteSpace(request.Status))
        {
            throw new RequestValidationException("reference", "eventId, reference (payout id) and status are required.");
        }

        var outcome = await handler.HandleAsync(
            new ProviderWebhookCommand(providerCode, request.EventId, payoutItemId, request.Status, request.ProviderReference, request.ErrorCode, request.ErrorMessage),
            cancellationToken);
        return Results.Ok(new { outcome = outcome.ToString() });
    }
}
