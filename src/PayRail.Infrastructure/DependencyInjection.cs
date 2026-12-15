using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Operations;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Abstractions.Storage;
using PayRail.Application.Reconciliation;
using PayRail.Infrastructure.Messaging;
using PayRail.Infrastructure.Messaging.AzureServiceBus;
using PayRail.Infrastructure.Messaging.RabbitMq;
using PayRail.Infrastructure.Observability;
using PayRail.Infrastructure.Persistence;
using PayRail.Infrastructure.Providers;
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

        services.AddPayRailMessaging(configuration);
        services.AddPayRailProviders(configuration);
        services.AddPayRailWorkers(configuration);
        return services;
    }

    public static IServiceCollection AddPayRailMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(MessagingOptions.SectionName);
        services.Configure<MessagingOptions>(section);
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));
        services.AddScoped<OutboxDispatcher>();
        services.AddHostedService<OutboxDispatcherWorker>();
        services.AddSingleton<InboundMessageDispatcher>();

        var messaging = section.Get<MessagingOptions>() ?? new MessagingOptions();
        switch (messaging.Broker)
        {
            case BrokerKind.RabbitMq:
                services.AddSingleton<RabbitMqConnectionProvider>();
                services.AddSingleton<IMessageBrokerPublisher, RabbitMqPublisher>();
                if (messaging.ConsumersEnabled)
                {
                    services.AddHostedService<RabbitMqConsumerHost>();
                }

                break;
            case BrokerKind.AzureServiceBus:
                services.AddSingleton<ServiceBusClientProvider>();
                services.AddSingleton<IMessageBrokerPublisher, AzureServiceBusPublisher>();
                if (messaging.ConsumersEnabled)
                {
                    services.AddHostedService<AzureServiceBusConsumerHost>();
                }

                break;
            default:
                throw new InvalidOperationException($"Unsupported broker {messaging.Broker}.");
        }

        return services;
    }

    /// <summary>
    /// Registers the active rail (<c>Providers:Active</c>). Multi-provider routing is Phase 2 (§11.5.3).
    /// </summary>
    public static IServiceCollection AddPayRailProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ChaosMockProviderOptions>(configuration.GetSection(ChaosMockProviderOptions.SectionName));
        services.AddSingleton<ChaosMockProvider>();

        var active = configuration["Providers:Active"] ?? ChaosMockProvider.Code;
        switch (active)
        {
            case ChaosMockProvider.Code:
                services.AddSingleton<IPayoutProviderAdapter>(sp => sp.GetRequiredService<ChaosMockProvider>());
                break;
            case MobileMoneyAdapter.Code:
                services.AddProviderClient<MobileMoneyAdapter>(MobileMoneyAdapter.Code, Bind(configuration, "Providers:MobileMoney"));
                services.AddTransient<IPayoutProviderAdapter>(sp => sp.GetRequiredService<MobileMoneyAdapter>());
                break;
            case BankTransferAdapter.Code:
                services.AddProviderClient<BankTransferAdapter>(BankTransferAdapter.Code, Bind(configuration, "Providers:BankTransfer"));
                services.AddTransient<IPayoutProviderAdapter>(sp => sp.GetRequiredService<BankTransferAdapter>());
                break;
            default:
                throw new InvalidOperationException($"Unknown provider '{active}'.");
        }

        return services;
    }

    private static HttpProviderOptions Bind(IConfiguration configuration, string section) =>
        configuration.GetSection(section).Get<HttpProviderOptions>() ?? new HttpProviderOptions();

    public static IServiceCollection AddPayRailWorkers(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IngestionWorkerOptions>(configuration.GetSection(IngestionWorkerOptions.SectionName));
        services.AddHostedService<BatchIngestionWorker>();
        services.Configure<FinalizerWorkerOptions>(configuration.GetSection(FinalizerWorkerOptions.SectionName));
        services.AddHostedService<BatchFinalizerWorker>();
        services.Configure<ReconciliationOptions>(configuration.GetSection(ReconciliationOptions.SectionName));
        services.AddHostedService<PayoutReconciliationWorker>();
        services.AddSingleton<IOperationalAlerts, OperationalAlerts>();
        return services;
    }
}
