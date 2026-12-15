using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Ingestion;

namespace PayRail.Application;

public static class DependencyInjection
{
    /// <summary>Explicit registrations: no assembly scanning, no mediator.</summary>
    public static IServiceCollection AddPayRailApplication(this IServiceCollection services)
    {
        services.AddSingleton<IBulkPayoutStreamReader, CsvPayoutStreamReader>();
        services.AddScoped<BatchIngestionService>();
        return services;
    }
}
