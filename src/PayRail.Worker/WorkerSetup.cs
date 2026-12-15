using Microsoft.Extensions.DependencyInjection.Extensions;
using PayRail.Application;
using PayRail.Application.Abstractions.Operations;
using PayRail.Application.Reconciliation;
using PayRail.Infrastructure;
using PayRail.Infrastructure.Observability;
using PayRail.Worker.Services;
using PayRail.Worker.Workers;

namespace PayRail.Worker;

/// <summary>
/// Everything the worker runs, in one place, so <c>Program.cs</c> and the integration tests start exactly the same
/// thing. Read top to bottom, it follows the money:
/// <code>
/// uploaded file ──► BatchIngestionWorker ──► outbox ──► OutboxDispatcherWorker ──► broker
///                                                                                   │
///        BatchFinalizerWorker ◄── payouts Succeeded/Failed ◄── saga consumers ◄─────┘
///                                         ▲
///                    PayoutReconciliationWorker (unclear outcomes)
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
            .AddPayRailMessaging(configuration)            // OutboxDispatcherWorker + saga consumers on the broker
            .AddPayRailPollingWorkers(configuration);      // ingestion, reconciliation, finalizer
    }

    /// <summary>
    /// Each polling job is a pair: a <b>Worker</b> (<c>Workers/</c>: when to run) and a <b>WorkerService</b>
    /// (<c>Services/</c>: what one run does). Each can be switched off:
    /// <list type="table">
    /// <item><term>BatchIngestionWorker</term><description><c>Workers:Ingestion:Enabled</c></description></item>
    /// <item><term>PayoutReconciliationWorker</term><description><c>Reconciliation:Enabled</c></description></item>
    /// <item><term>BatchFinalizerWorker</term><description><c>Workers:Finalizer:Enabled</c></description></item>
    /// </list>
    /// </summary>
    private static IServiceCollection AddPayRailPollingWorkers(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IngestionWorkerOptions>(configuration.GetSection(IngestionWorkerOptions.SectionName));
        services.Configure<ReconciliationOptions>(configuration.GetSection(ReconciliationOptions.SectionName));
        services.Configure<FinalizerWorkerOptions>(configuration.GetSection(FinalizerWorkerOptions.SectionName));
        services.TryAddSingleton<IOperationalAlerts, OperationalAlerts>();

        services.AddSingleton<IBatchIngestionWorkerService, BatchIngestionWorkerService>();
        services.AddHostedService<BatchIngestionWorker>();

        services.AddSingleton<IPayoutReconciliationWorkerService, PayoutReconciliationWorkerService>();
        services.AddHostedService<PayoutReconciliationWorker>();

        services.AddSingleton<IBatchFinalizerWorkerService, BatchFinalizerWorkerService>();
        services.AddHostedService<BatchFinalizerWorker>();
        return services;
    }
}
