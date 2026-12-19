using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Entities;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class PayoutBatchStatusChangeRepository(PayRailDbContext db) : IPayoutBatchStatusChangeRepository
{
    public void Add(PayoutBatchStatusChange change) => db.PayoutBatchStatusChanges.Add(change);
}
