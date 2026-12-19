using PayRail.Application.Abstractions.Handlers;
using PayRail.Application.Common;
using PayRail.Domain.Enums;

namespace PayRail.Application.Queries;

public sealed record GetPayoutBatchQuery(Guid BatchId);

public sealed record ListPayoutItemsQuery(Guid BatchId, PayoutStatus? Status, int AfterLine, int Take);

public sealed record GetFundingAccountQuery(Guid AccountId);

public sealed record GetPayoutBatchStatusHistoryQuery(Guid BatchId);

public sealed class GetPayoutBatchHandler(IPayoutReadRepository reads) : IQueryHandler<GetPayoutBatchQuery, PayoutBatchView>
{
    public async Task<PayoutBatchView> HandleAsync(GetPayoutBatchQuery query, CancellationToken cancellationToken) =>
        await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
}

/// <summary>Keyset-paginated items. Recipient identifiers are masked (§7.4).</summary>
public sealed class ListPayoutItemsHandler(IPayoutReadRepository reads) : IQueryHandler<ListPayoutItemsQuery, Page<PayoutItemView>>
{
    public const int MaxPageSize = 500;

    public async Task<Page<PayoutItemView>> HandleAsync(ListPayoutItemsQuery query, CancellationToken cancellationToken)
    {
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
public sealed class GetPayoutBatchStatusHistoryHandler(IPayoutReadRepository reads)
    : IQueryHandler<GetPayoutBatchStatusHistoryQuery, IReadOnlyList<PayoutBatchStatusChangeView>>
{
    public async Task<IReadOnlyList<PayoutBatchStatusChangeView>> HandleAsync(GetPayoutBatchStatusHistoryQuery query, CancellationToken cancellationToken)
    {
        _ = await reads.GetBatchAsync(query.BatchId, cancellationToken) ?? throw new NotFoundException("Payout batch", query.BatchId);
        return await reads.ListBatchStatusChangesAsync(query.BatchId, cancellationToken);
    }
}

public sealed class GetFundingAccountHandler(IPayoutReadRepository reads) : IQueryHandler<GetFundingAccountQuery, FundingAccountView>
{
    public async Task<FundingAccountView> HandleAsync(GetFundingAccountQuery query, CancellationToken cancellationToken) =>
        await reads.GetAccountAsync(query.AccountId, cancellationToken) ?? throw new NotFoundException("Funding account", query.AccountId);
}
