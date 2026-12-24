using IdempotentShield.AspNetCore;
using PayRail.Api.Middleware;
using PayRail.Infrastructure.Persistence;

namespace PayRail.Api.Hosting;

/// <summary>Startup tasks, middleware order and route mapping for the API host.</summary>
internal static class WebApplicationExtensions
{
    /// <summary>
    /// Optional startup migration and the Development seed. Migrating on startup is opt-in for local use;
    /// production runs migrations as a separate, privileged deployment step.
    /// </summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await PersistenceSetup.MigrateAsync(
                app.Configuration.GetConnectionString("PayRailAdmin")
                    ?? throw new InvalidOperationException("Connection string 'PayRailAdmin' is required when Database:MigrateOnStartup is true."));
        }

        if (app.Environment.IsDevelopment())
        {
            await DevelopmentSeeder.SeedAsync(app.Services, app.Configuration, app.Logger);
        }
    }

    /// <summary>
    /// Order matters: client IP from a trusted proxy → request log → errors → correlation id → bearer token → tenant + user → routing → sign-in rate limit
    /// → webhook signature + idempotency → endpoint.
    /// </summary>
    public static WebApplication UsePayRailPipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UsePayRailRequestLogging();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseAuthentication();
        app.UseMiddleware<TenantResolutionMiddleware>();
        app.UseRouting();
        app.UseRateLimiter();
        app.UseIdempotentShield();
        return app;
    }

    public static WebApplication MapPayRailEndpoints(this WebApplication app)
    {
        app.MapPayRailApiDocs();

        app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new() { Predicate = c => c.Tags.Contains("ready") });

        app.MapControllers();
        return app;
    }

    /// <summary>OpenAPI document and Swagger UI: on in Development, elsewhere only when OpenApi:Enabled is set.</summary>
    private static void MapPayRailApiDocs(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() && !app.Configuration.GetValue<bool>("OpenApi:Enabled"))
        {
            return;
        }

        app.MapOpenApi();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/openapi/v1.json", "PayRail API v1");
            options.DocumentTitle = "PayRail API";
            options.EnablePersistAuthorization();
        });
    }
}
