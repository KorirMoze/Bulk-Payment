using PayRail.Application;
using PayRail.Application.Abstractions.Operations;
using PayRail.Application.Reconciliation;
using PayRail.Infrastructure;
using PayRail.Infrastructure.Observability;
using PayRail.Worker.Jobs;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace PayRail.Worker;

/// <summary>
/// Everything the worker runs, in one place, so <c>Program.cs</c> and the integration tests start exactly the same
/// thing. Read top to bottom, it follows the money:
/// <code>
/// uploaded file ──► BatchIngestionJob ──► outbox ──► OutboxDispatcher ──► broker
///                                                                          │
///        BatchFinalizerJob ◄── items Succeeded/Failed ◄── saga consumers ◄─┘
///                                       ▲
///                 PayoutReconciliationJob (unclear outcomes)
/// </code>
/// </summary>
public static class WorkerSetup
{
    public static IServiceCollection AddPayRailWorker(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);

        return services
            .AddPayRailPayoutProcessing()                  // use cases: ingest, pay, reconcile, finalize
            .AddPayRailDataStores(configuration)           // PostgreSQL + uploaded files (shared with the API)
            .AddPayRailPaymentProviders(configuration)     // the payout rail: chaos mock, mobile money or bank
            .AddPayRailMessaging(configuration)            // outbox dispatcher + saga consumers on the broker
            .AddPayoutJobs(configuration);                 // ingestion, reconciliation, finalizer (Jobs/)
    }

    /// <summary>
    /// The scheduled jobs in <c>Jobs/</c>. Each one polls on its own interval and can be switched off:
    /// <list type="table">
    /// <item><term>BatchIngestionJob</term><description><c>Workers:Ingestion:Enabled</c></description></item>
    /// <item><term>PayoutReconciliationJob</term><description><c>Reconciliation:Enabled</c></description></item>
    /// <item><term>BatchFinalizerJob</term><description><c>Workers:Finalizer:Enabled</c></description></item>
    /// </list>
    /// </summary>
    private static IServiceCollection AddPayoutJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IngestionJobOptions>(configuration.GetSection(IngestionJobOptions.SectionName));
        services.Configure<ReconciliationOptions>(configuration.GetSection(ReconciliationOptions.SectionName));
        services.Configure<FinalizerJobOptions>(configuration.GetSection(FinalizerJobOptions.SectionName));
        services.TryAddSingleton<IOperationalAlerts, OperationalAlerts>();

        services.AddHostedService<BatchIngestionJob>();
        services.AddHostedService<PayoutReconciliationJob>();
        services.AddHostedService<BatchFinalizerJob>();
        return services;
    }
}
