using PayRail.Api.Hosting;
using PayRail.Application;
using PayRail.Infrastructure;
using Serilog;

Log.Logger = LoggingExtensions.CreateStartupLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddPayRailSerilog();
    builder.Services
        .AddPayRailApplication()
        .AddPayRailInfrastructure(builder.Configuration)
        .AddPayRailApi(builder.Configuration);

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
