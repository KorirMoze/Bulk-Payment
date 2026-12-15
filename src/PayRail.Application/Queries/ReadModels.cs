using PayRail.Domain.Batches;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Queries;

public sealed record PayoutBatchView(
    Guid Id,
    Guid SourceAccountId,
    string FileName,
    string Currency,
    BatchStatus Status,
    int ChunkSize,
    int? ExpectedItemCount,
    decimal? TotalAmount,
    int? SucceededCount,
    int? FailedCount,
    DateTime CreatedOnUtc,
    DateTime? CompletedOnUtc,
    IReadOnlyDictionary<PayoutStatus, int> ItemCounts);

public sealed record PayoutItemView(
    Guid Id,
    int LineNumber,
    string RecipientIdentifier,
    decimal Amount,
    string Currency,
    string? ExternalReference,
    string? ProviderReference,
    PayoutStatus Status,
    string? FailureCode,
    string? FailureReason,
    DateTime UpdatedOnUtc);

public sealed record FundingAccountView(Guid Id, string Currency, decimal AvailableBalance, decimal ReservedBalance);

public sealed record Page<T>(IReadOnlyList<T> Items, int? NextAfterLine);

/// <summary>Read-side port (no tracking, tenant-filtered).</summary>
public interface IPayoutReadRepository
{
    Task<PayoutBatchView?> GetBatchAsync(Guid batchId, CancellationToken cancellationToken);

    Task<Page<PayoutItemView>> ListItemsAsync(Guid batchId, PayoutStatus? status, int afterLine, int take, CancellationToken cancellationToken);

    Task<FundingAccountView?> GetAccountAsync(Guid accountId, CancellationToken cancellationToken);
}
