using PayRail.Domain.Enums;

namespace PayRail.Application.Queries;

public sealed record PayoutBatchStatusChangeView(
    BatchStatus? FromStatus,
    BatchStatus ToStatus,
    string? Reason,
    DateTime OccurredOnUtc);
