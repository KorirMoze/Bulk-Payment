using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Abstractions.Identity;
using PayRail.Application.Common;
using PayRail.Application.Identity;
using PayRail.Domain.Enums;

namespace PayRail.Application.Queries;

public sealed record GetPayoutBatchQuery(Guid BatchId);

public sealed record ListPayoutItemsQuery(Guid BatchId, PayoutStatus? Status, int AfterLine, int Take);

public sealed record GetFundingAccountQuery(Guid AccountId);

public sealed record GetPayoutBatchStatusHistoryQuery(Guid BatchId);

public sealed record ListPayoutBatchesQuery(Guid? SourceAccountId, BatchStatus? Status, string? PageToken, int Take);

public sealed record GetPayoutBatchLedgerSummaryQuery(Guid BatchId);

public sealed record ExportPayoutItemsQuery(Guid BatchId, PayoutStatus? Status);

public sealed record ListFundingAccountsQuery;

public sealed record GetOpsSummaryQuery(DateTime FromUtc, DateTime ToUtc);

public sealed class GetPayoutBatchHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<GetPayoutBatchQuery, PayoutBatchView>
{
    public async Task<PayoutBatchView> HandleAsync(GetPayoutBatchQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        return await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
    }
}

/// <summary>Keyset-paginated items. Recipient identifiers are masked (§7.4).</summary>
public sealed class ListPayoutItemsHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>>
{
    public const int MaxPageSize = 500;

    public async Task<Page<PayoutItemView>> HandleAsync(ListPayoutItemsQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        if (query.Take is < 1 or > MaxPageSize)
        {
            throw new RequestValidationException("take", $"Page size must be between 1 and {MaxPageSize}.");
        }

        _ = await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
        var page = await reads.ListItemsAsync(query.BatchId, query.Status, Math.Max(0, query.AfterLine), query.Take, cancellationToken);
        return page with { Items = page.Items.Select(i => i with { RecipientIdentifier = PiiMask.Mask(i.RecipientIdentifier) }).ToList() };
    }
}

/// <summary>The batch's timeline, oldest first. 404 when the batch is not visible to the tenant.</summary>
public sealed class GetPayoutBatchStatusHistoryHandler(IPayoutReadRepository reads, IPermissionChecker permissions)
    : IQueryHandler<GetPayoutBatchStatusHistoryQuery, IReadOnlyList<PayoutBatchStatusChangeView>>
{
    public async Task<IReadOnlyList<PayoutBatchStatusChangeView>> HandleAsync(GetPayoutBatchStatusHistoryQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        _ = await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
        return await reads.ListBatchStatusChangesAsync(query.BatchId, cancellationToken);
    }
}

public sealed class GetFundingAccountHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<GetFundingAccountQuery, FundingAccountView>
{
    public async Task<FundingAccountView> HandleAsync(GetFundingAccountQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        return await reads.GetAccountAsync(query.AccountId, cancellationToken) ?? throw new NotFoundException("Funding account", query.AccountId);
    }
}

/// <summary>Batches newest first, keyset-paged with an opaque page token.</summary>
public sealed class ListPayoutBatchesHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<ListPayoutBatchesQuery, TokenPage<PayoutBatchSummaryView>>
{
    public const int MaxPageSize = 100;

    public Task<TokenPage<PayoutBatchSummaryView>> HandleAsync(ListPayoutBatchesQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        if (query.Take is < 1 or > MaxPageSize)
        {
            throw new RequestValidationException("take", $"Page size must be between 1 and {MaxPageSize}.");
        }

        return reads.ListBatchesAsync(query.SourceAccountId, query.Status, BatchPageToken.Decode(query.PageToken), query.Take, cancellationToken);
    }
}

/// <summary>The batch's ledger totals and whether they match the amount still in flight. 404 when not visible.</summary>
public sealed class GetPayoutBatchLedgerSummaryHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<GetPayoutBatchLedgerSummaryQuery, PayoutBatchLedgerSummaryView>
{
    public async Task<PayoutBatchLedgerSummaryView> HandleAsync(GetPayoutBatchLedgerSummaryQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        var batch = await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
        return await reads.GetBatchLedgerSummaryAsync(batch.Id, batch.Currency, cancellationToken);
    }
}

/// <summary>
/// The batch's items for a CSV download, recipients masked (§7.4). The batch is checked before the stream is handed
/// back, so a missing batch is still a 404 and not a half-written file.
/// </summary>
public sealed class ExportPayoutItemsHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<ExportPayoutItemsQuery, IAsyncEnumerable<PayoutItemView>>
{
    public async Task<IAsyncEnumerable<PayoutItemView>> HandleAsync(ExportPayoutItemsQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        _ = await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
        return Mask(reads.StreamItemsAsync(query.BatchId, query.Status, cancellationToken));
    }

    private static async IAsyncEnumerable<PayoutItemView> Mask(IAsyncEnumerable<PayoutItemView> items)
    {
        await foreach (var item in items)
        {
            yield return item with { RecipientIdentifier = PiiMask.Mask(item.RecipientIdentifier) };
        }
    }
}

public sealed class ListFundingAccountsHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<ListFundingAccountsQuery, IReadOnlyList<FundingAccountView>>
{
    public Task<IReadOnlyList<FundingAccountView>> HandleAsync(ListFundingAccountsQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        return reads.ListAccountsAsync(cancellationToken);
    }
}

/// <summary>Tenant-wide figures for a period of at most 366 days. The caller picks the period (e.g. a month in EAT).</summary>
public sealed class GetOpsSummaryHandler(IPayoutReadRepository reads, IPermissionChecker permissions) : IQueryHandler<GetOpsSummaryQuery, OpsSummaryView>
{
    public static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(366);

    public Task<OpsSummaryView> HandleAsync(GetOpsSummaryQuery query, CancellationToken cancellationToken)
    {
        permissions.Demand(Permission.ViewPayouts);
        var from = DateTime.SpecifyKind(query.FromUtc, DateTimeKind.Utc);
        var to = DateTime.SpecifyKind(query.ToUtc, DateTimeKind.Utc);
        if (to <= from)
        {
            throw new RequestValidationException("to", "'to' must be later than 'from'.");
        }

        if (to - from > MaxPeriod)
        {
            throw new RequestValidationException("to", "The period can be at most 366 days.");
        }

        return reads.GetOpsSummaryAsync(from, to, cancellationToken);
    }
}
