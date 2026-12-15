using PayRail.Infrastructure.Observability;
using PayRail.Worker;
using Serilog;

// PayRail Worker: does the payout processing in the background. It has no HTTP endpoints.
// Safe to run several copies: work is claimed with row locks, inbox deduplication and deterministic ids.

Log.Logger = ObservabilitySetup.CreateStartupLogger();

try
{
    var builder = Host.CreateApplicationBuilder(args);

    builder.AddPayRailObservability(serviceName: "payrail-worker");
    builder.Services.AddPayRailWorker(builder.Configuration);

    await builder.Build().RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "PayRail Worker terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}
