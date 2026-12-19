using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

/// <summary>Append-only: rows are added, never changed. Reads go through <c>IPayoutReadRepository</c>.</summary>
public interface IPayoutBatchStatusChangeRepository
{
    void Add(PayoutBatchStatusChange change);
}
