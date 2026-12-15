using PayRail.Api.Hosting;
using PayRail.Application;
using PayRail.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddPayRailApplication()
    .AddPayRailInfrastructure(builder.Configuration)
    .AddPayRailApi(builder.Configuration);

var app = builder.Build();

await app.PrepareDatabaseAsync();

app.UsePayRailPipeline();
app.MapPayRailEndpoints();

await app.RunAsync();

/// <summary>Entry point; public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
