using IdempotentShield.AspNetCore;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using PayRail.Api.Middleware;

namespace PayRail.Api.OpenApi;

/// <summary>
/// Describes the API-key scheme so Swagger UI offers "Authorize". Tenant endpoints require it; provider webhooks
/// authenticate by HMAC signature instead (§7.2) and are left without the requirement.
/// </summary>
internal sealed class ApiKeySecurityTransformer(IOptions<TenancyOptions> tenancy) : IOpenApiDocumentTransformer, IOpenApiOperationTransformer
{
    public const string SchemeId = "ApiKey";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info.Title = "PayRail Bulk Payout Engine";
        document.Info.Description = "Bulk disbursements with an append-only ledger. Authenticate with the tenant API key; "
            + "batch creation requires an Idempotency-Key header.";
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeId] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = tenancy.Value.ApiKeyHeader,
            Description = "Tenant API key (configured hashed under Tenancy:ApiKeys).",
        };
        return Task.CompletedTask;
    }

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var path = context.Description.RelativePath ?? string.Empty;
        if (path.StartsWith(TenantResolutionMiddleware.WebhookPrefix.TrimStart('/'), StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(SchemeId, context.Document)] = [],
        });
        return Task.CompletedTask;
    }
}

/// <summary>Documents the headers the edge reads: Idempotency-Key, X-Correlation-Id and the webhook signature.</summary>
internal sealed class EdgeHeadersOperationTransformer(
    IOptions<IdempotencyOptions> idempotency,
    IOptions<WebhookSignatureOptions> webhooks) : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        operation.Parameters ??= [];

        if (metadata.OfType<RequireIdempotencyKeyAttribute>().Any())
        {
            operation.Parameters.Add(Header(
                idempotency.Value.HeaderName,
                required: true,
                $"Unique per logical request (1-{idempotency.Value.MaxKeyLength} chars). Retries with the same key and payload "
                + "replay the original response; a request still in progress returns 409."));
        }

        if (metadata.OfType<RequireWebhookSignatureAttribute>().Any())
        {
            operation.Parameters.Add(Header(
                webhooks.Value.SignatureHeader,
                required: true,
                "HMAC-SHA256 signature: t={unix},v1={hex(HMAC(secret, t + \".\" + body))}. Max 5 minutes clock skew."));
        }

        operation.Parameters.Add(Header(
            CorrelationIdMiddleware.HeaderName,
            required: false,
            "Optional GUID; generated when missing and echoed on the response."));
        return Task.CompletedTask;
    }

    private static OpenApiParameter Header(string name, bool required, string description) => new()
    {
        Name = name,
        In = ParameterLocation.Header,
        Required = required,
        Description = description,
        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
    };
}
