using Microsoft.Extensions.DependencyInjection;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Batches;
using PayRail.Application.Batches.Create;
using PayRail.Application.Queries;
using PayRail.Application.Webhooks;
using PayRail.Application.Ingestion;
using PayRail.Application.Payouts;
using PayRail.Application.Reconciliation;
using PayRail.Contracts;

namespace PayRail.Application;

public static class DependencyInjection
{
    /// <summary>Explicit registrations: no assembly scanning, no mediator.</summary>
    public static IServiceCollection AddPayRailApplication(this IServiceCollection services)
    {
        services.AddSingleton<IBulkPayoutStreamReader, CsvPayoutStreamReader>();
        services.AddScoped<BatchIngestionService>();
        services.AddScoped<BatchFinalizer>();
        services.AddScoped<PayoutReconciliationService>();

        services.AddScoped<ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult>, CreatePayoutBatchHandler>();
        services.AddScoped<ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome>, ProviderWebhookHandler>();
        services.AddScoped<IQueryHandler<GetPayoutBatchQuery, PayoutBatchView>, GetPayoutBatchHandler>();
        services.AddScoped<IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>>, ListPayoutItemsHandler>();
        services.AddScoped<IQueryHandler<GetFundingAccountQuery, FundingAccountView>, GetFundingAccountHandler>();

        services.AddScoped<IIntegrationEventConsumer<PayoutItemRequestedEvent>, PayoutDisbursementConsumer>();
        services.AddScoped<IIntegrationEventConsumer<PayoutItemSucceededEvent>, PayoutSettlementConsumer>();
        services.AddScoped<IIntegrationEventConsumer<PayoutItemFailedEvent>, PayoutCompensationConsumer>();
        return services;
    }
}
