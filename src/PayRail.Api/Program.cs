using PayRail.Api.Hosting;
using PayRail.Application;
using PayRail.Infrastructure;
using PayRail.Infrastructure.Observability;
using Serilog;

// PayRail API: accepts payout batches and provider webhooks, and answers status queries.
// It only writes to the database (including the outbox). All payout processing runs in PayRail.Worker.

Log.Logger = ObservabilitySetup.CreateStartupLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddPayRailObservability(serviceName: "payrail-api");

    builder.Services
        .AddPayRailRequestHandlers()                     // use cases: create batch, webhook, queries
        .AddPayRailDataStores(builder.Configuration)     // PostgreSQL + uploaded files
        .AddPayRailApi(builder.Configuration, builder.Environment); // HTTP, Swagger, sign-in, idempotency (Redis), health checks

    var app = builder.Build();

    await app.PrepareDatabaseAsync();

    app.UsePayRailPipeline();
    app.MapPayRailEndpoints();

    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "PayRail API terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Entry point; public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
