using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PayRail.Application.Abstractions.Audit;
using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Audit;
using PayRail.Application.Abstractions.Messaging;
using PayRail.Application.Batches;
using PayRail.Application.Batches.Create;
using PayRail.Application.Identity;
using PayRail.Application.Identity.ApiKeys;
using PayRail.Application.Identity.Users;
using PayRail.Application.Ingestion;
using PayRail.Application.Payouts;
using PayRail.Application.Queries;
using PayRail.Application.Reconciliation;
using PayRail.Application.Webhooks;
using PayRail.Contracts;

namespace PayRail.Application;

/// <summary>
/// The application's use cases, grouped by the process that runs them. Everything is registered explicitly:
/// no assembly scanning, no mediator. Both methods are safe to call in the same container (tests do).
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// What the <b>API</b> does when a request arrives: sign in, manage users and keys, create a batch, accept a provider
    /// webhook, answer queries.
    /// </summary>
    public static IServiceCollection AddPayRailRequestHandlers(this IServiceCollection services)
    {
        // Who is calling, and what they may do (§11.6.2). The edge sets CurrentUser; handlers ask IPermissionChecker.
        services.TryAddScoped<CurrentUser>();
        services.TryAddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
        services.TryAddScoped<IPermissionChecker, PermissionChecker>();
        services.TryAddScoped<IAuditTrail, AuditTrail>();

        services.TryAddScoped<ICommandHandler<SignInCommand, SignedIn>, SignInHandler>();
        services.TryAddScoped<ICommandHandler<ChangePasswordCommand, UserView>, ChangePasswordHandler>();
        services.TryAddScoped<ICommandHandler<CreateUserCommand, UserView>, CreateUserHandler>();
        services.TryAddScoped<ICommandHandler<UpdateUserRolesCommand, UserView>, UpdateUserRolesHandler>();
        services.TryAddScoped<ICommandHandler<SetUserActiveCommand, UserView>, SetUserActiveHandler>();
        services.TryAddScoped<ICommandHandler<CreateApiKeyCommand, CreatedApiKey>, CreateApiKeyHandler>();
        services.TryAddScoped<ICommandHandler<RevokeApiKeyCommand, ApiKeyView>, RevokeApiKeyHandler>();
        services.TryAddScoped<IQueryHandler<GetCurrentUserQuery, CurrentUserView>, GetCurrentUserHandler>();
        services.TryAddScoped<IQueryHandler<ListUsersQuery, IReadOnlyList<UserView>>, ListUsersHandler>();
        services.TryAddScoped<IQueryHandler<ListApiKeysQuery, IReadOnlyList<ApiKeyView>>, ListApiKeysHandler>();

        services.TryAddScoped<ICommandHandler<CreatePayoutBatchCommand, CreatePayoutBatchResult>, CreatePayoutBatchHandler>();
        services.TryAddScoped<ICommandHandler<ProviderWebhookCommand, ProviderWebhookOutcome>, ProviderWebhookHandler>();

        services.TryAddScoped<IQueryHandler<GetPayoutBatchQuery, PayoutBatchView>, GetPayoutBatchHandler>();
        services.TryAddScoped<IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>>, ListPayoutItemsHandler>();
        services.TryAddScoped<IQueryHandler<GetPayoutBatchStatusHistoryQuery, IReadOnlyList<PayoutBatchStatusChangeView>>, GetPayoutBatchStatusHistoryHandler>();
        services.TryAddScoped<IQueryHandler<GetFundingAccountQuery, FundingAccountView>, GetFundingAccountHandler>();
        services.TryAddScoped<IQueryHandler<ListPayoutBatchesQuery, TokenPage<PayoutBatchSummaryView>>, ListPayoutBatchesHandler>();
        services.TryAddScoped<IQueryHandler<GetPayoutBatchLedgerSummaryQuery, PayoutBatchLedgerSummaryView>, GetPayoutBatchLedgerSummaryHandler>();
        services.TryAddScoped<IQueryHandler<ExportPayoutItemsQuery, IAsyncEnumerable<PayoutItemView>>, ExportPayoutItemsHandler>();
        services.TryAddScoped<IQueryHandler<ListFundingAccountsQuery, IReadOnlyList<FundingAccountView>>, ListFundingAccountsHandler>();
        services.TryAddScoped<IQueryHandler<GetOpsSummaryQuery, OpsSummaryView>, GetOpsSummaryHandler>();
        return services;
    }

    /// <summary>
    /// What the <b>worker</b> does in the background, in the order money moves:
    /// ingest the file → pay each item (saga consumers) → resolve unclear outcomes → close the batch.
    /// </summary>
    public static IServiceCollection AddPayRailPayoutProcessing(this IServiceCollection services)
    {
        // 1. Ingestion: stream the CSV, reserve funds chunk by chunk (§5).
        services.TryAddSingleton<IBulkPayoutStreamReader, CsvPayoutStreamReader>();
        services.TryAddScoped<BatchIngestionService>();

        // 2. Saga consumers: disburse, then settle or compensate (§4).
        services.TryAddScoped<IIntegrationEventConsumer<PayoutItemRequestedEvent>, PayoutDisbursementConsumer>();
        services.TryAddScoped<IIntegrationEventConsumer<PayoutItemSucceededEvent>, PayoutSettlementConsumer>();
        services.TryAddScoped<IIntegrationEventConsumer<PayoutItemFailedEvent>, PayoutCompensationConsumer>();

        // 3. Reconciliation: ask the provider about items stuck in Processing (§4.3).
        services.TryAddScoped<PayoutReconciliationService>();

        // 4. Finalization: mark the batch Completed / PartiallyFailed / Failed.
        services.TryAddScoped<BatchFinalizer>();
        return services;
    }
}
