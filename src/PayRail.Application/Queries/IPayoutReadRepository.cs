using PayRail.Domain.Payouts;

namespace PayRail.Application.Queries;

/// <summary>Read-side port (no tracking, tenant-filtered).</summary>
public interface IPayoutReadRepository
{
    Task<PayoutBatchView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken);

    Task<Page<PayoutItemView>> ListItemsAsync(Guid batchId, PayoutStatus? status, int afterLine, int take, CancellationToken cancellationToken);

    Task<FundingAccountView?> GetAccountAsync(Guid accountId, CancellationToken cancellationToken);
}
