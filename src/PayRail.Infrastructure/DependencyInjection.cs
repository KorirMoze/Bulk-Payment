using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Storage;
using PayRail.Infrastructure.Persistence;
using PayRail.Infrastructure.Storage;
using PayRail.Infrastructure.Workers;

namespace PayRail.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPayRailInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("PayRail")
            ?? throw new InvalidOperationException("Connection string 'PayRail' is not configured.");

        services.AddPayRailPersistence(connectionString);

        services.Configure<FileStorageOptions>(configuration.GetSection(FileStorageOptions.SectionName));
        services.AddSingleton<IFileStorage, LocalFileStorage>();

        services.Configure<IngestionWorkerOptions>(configuration.GetSection(IngestionWorkerOptions.SectionName));
        services.AddHostedService<BatchIngestionWorker>();

        return services;
    }
}
