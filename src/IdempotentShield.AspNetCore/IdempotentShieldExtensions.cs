using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IdempotentShield.AspNetCore;

public static class IdempotentShieldExtensions
{
    /// <summary>Registers the Redis store and options. Requires an <c>IConnectionMultiplexer</c> registration.</summary>
    public static IServiceCollection AddIdempotentShield(this IServiceCollection services, IConfiguration configuration, Action<IdempotencyOptions>? configure = null)
    {
        services.Configure<IdempotencyOptions>(configuration.GetSection(IdempotencyOptions.SectionName));
        if (configure is not null)
        {
            services.PostConfigure(configure);
        }

        services.Configure<WebhookSignatureOptions>(configuration.GetSection(WebhookSignatureOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IIdempotencyStore, RedisIdempotencyStore>();
        return services;
    }

    /// <summary>Adds both middlewares. Place after routing and authentication/tenant resolution.</summary>
    public static IApplicationBuilder UseIdempotentShield(this IApplicationBuilder app) =>
        app.UseMiddleware<WebhookSignatureMiddleware>().UseMiddleware<IdempotencyMiddleware>();

    public static TBuilder RequireIdempotencyKey<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new RequireIdempotencyKeyAttribute());

    public static TBuilder RequireWebhookSignature<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new RequireWebhookSignatureAttribute());
}
