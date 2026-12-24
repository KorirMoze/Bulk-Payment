using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PayRail.Application.Abstractions.Factories;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Providers;
using PayRail.Application.Abstractions.Storage;
using PayRail.Infrastructure.Factories;
using PayRail.Infrastructure.Identity;
using PayRail.Infrastructure.Messaging;
using PayRail.Infrastructure.Messaging.AzureServiceBus;
using PayRail.Infrastructure.Messaging.RabbitMq;
using PayRail.Infrastructure.Persistence;
using PayRail.Infrastructure.Providers;
using PayRail.Infrastructure.Storage;

namespace PayRail.Infrastructure;

/// <summary>
/// Adapters to the outside world, grouped so each host reads as a list of what it talks to:
/// <code>
/// API     → AddPayRailDataStores
/// Worker  → AddPayRailDataStores, AddPayRailPaymentProviders, AddPayRailMessaging
/// </code>
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Shared by the API and the worker: PostgreSQL (repositories, outbox, inbox, tenancy) and storage for uploaded
    /// payout files. Both processes must point <c>FileStorage:RootPath</c> at the same place.
    /// </summary>
    public static IServiceCollection AddPayRailDataStores(this IServiceCollection services, IConfiguration configuration)
    {
        // Fail at startup, not in a retry loop later: an empty value (the appsettings.json placeholder) counts as missing.
        var connectionString = configuration.GetConnectionString("PayRail") is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException("Connection string 'PayRail' is not configured.");

        services.AddPayRailPersistence(connectionString);
        services.AddPayRailEntityFactories();

        services.Configure<FileStorageOptions>(configuration.GetSection(FileStorageOptions.SectionName));
        services.TryAddSingleton<IFileStorage, LocalFileStorage>();
        return services;
    }

    /// <summary>
    /// The only way to create entities (Infrastructure/Factories). Stateless, so singletons. Called by
    /// <see cref="AddPayRailDataStores"/>; public for test hosts that wire their own persistence.
    /// </summary>
    public static IServiceCollection AddPayRailEntityFactories(this IServiceCollection services)
    {
        services.TryAddSingleton<IFundingAccountFactory, FundingAccountFactory>();
        services.TryAddSingleton<IPayoutBatchFactory, PayoutBatchFactory>();
        services.TryAddSingleton<IPayoutItemFactory, PayoutItemFactory>();
        services.TryAddSingleton<ILedgerEntryFactory, LedgerEntryFactory>();
        services.TryAddSingleton<IPayoutBatchStatusChangeFactory, PayoutBatchStatusChangeFactory>();
        services.TryAddSingleton<IBulkImportChunkFactory, BulkImportChunkFactory>();
        services.TryAddSingleton<IUserFactory, UserFactory>();
        services.TryAddSingleton<IApiKeyFactory, ApiKeyFactory>();
        services.TryAddSingleton<IAuditLogFactory, AuditLogFactory>();
        return services;
    }

    /// <summary>
    /// API only: password hashing and the cached credential lookup the edge uses to find who is calling (§11.6.2).
    /// </summary>
    public static IServiceCollection AddPayRailIdentity(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.TryAddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.TryAddSingleton<IPrincipalLookup, PrincipalLookup>();
        return services;
    }

    /// <summary>
    /// The message broker (RabbitMQ locally, Azure Service Bus in production) and the two background loops that use it:
    /// <list type="bullet">
    /// <item><b>Outbox dispatcher</b>: publishes committed outbox rows to the broker. The only code that publishes
    /// (§1.3). Switch: <c>Outbox:Enabled</c>.</item>
    /// <item><b>Consumer host</b>: receives events and runs the saga consumers (disburse, settle, compensate).
    /// Switch: <c>Messaging:ConsumersEnabled</c>.</item>
    /// </list>
    /// </summary>
    public static IServiceCollection AddPayRailMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        var messaging = configuration.GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new MessagingOptions();
        services.Configure<MessagingOptions>(configuration.GetSection(MessagingOptions.SectionName));
        services.Configure<OutboxOptions>(configuration.GetSection(OutboxOptions.SectionName));

        services.TryAddScoped<OutboxDispatcher>();
        services.TryAddSingleton<InboundMessageDispatcher>();
        services.AddHostedService<OutboxDispatcherWorker>();

        switch (messaging.Broker)
        {
            case BrokerKind.RabbitMq:
                services.TryAddSingleton<RabbitMqConnectionProvider>();
                services.TryAddSingleton<IMessageBrokerPublisher, RabbitMqPublisher>();
                if (messaging.ConsumersEnabled)
                {
                    services.AddHostedService<RabbitMqConsumerHost>();
                }

                break;
            case BrokerKind.AzureServiceBus:
                services.TryAddSingleton<ServiceBusClientProvider>();
                services.TryAddSingleton<IMessageBrokerPublisher, AzureServiceBusPublisher>();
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
    /// The payout rail selected by <c>Providers:Active</c>: <c>chaos-mock</c> (local), <c>mobile-money</c> or
    /// <c>bank-transfer</c>. Multi-provider routing is Phase 2 (§11.5.3).
    /// </summary>
    public static IServiceCollection AddPayRailPaymentProviders(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ChaosMockProviderOptions>(configuration.GetSection(ChaosMockProviderOptions.SectionName));
        services.TryAddSingleton<ChaosMockProvider>();

        var active = configuration["Providers:Active"] ?? ChaosMockProvider.Code;
        switch (active)
        {
            case ChaosMockProvider.Code:
                services.TryAddSingleton<IPayoutProviderAdapter>(sp => sp.GetRequiredService<ChaosMockProvider>());
                break;
            case MobileMoneyAdapter.Code:
                services.AddProviderClient<MobileMoneyAdapter>(MobileMoneyAdapter.Code, Bind(configuration, "Providers:MobileMoney"));
                services.TryAddTransient<IPayoutProviderAdapter>(sp => sp.GetRequiredService<MobileMoneyAdapter>());
                break;
            case BankTransferAdapter.Code:
                services.AddProviderClient<BankTransferAdapter>(BankTransferAdapter.Code, Bind(configuration, "Providers:BankTransfer"));
                services.TryAddTransient<IPayoutProviderAdapter>(sp => sp.GetRequiredService<BankTransferAdapter>());
                break;
            default:
                throw new InvalidOperationException($"Unknown provider '{active}'.");
        }

        return services;
    }

    private static HttpProviderOptions Bind(IConfiguration configuration, string section) =>
        configuration.GetSection(section).Get<HttpProviderOptions>() ?? new HttpProviderOptions();
}
