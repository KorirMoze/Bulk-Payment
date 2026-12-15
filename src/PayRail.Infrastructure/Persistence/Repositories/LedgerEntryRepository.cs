using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Entities;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class LedgerEntryRepository(PayRailDbContext db) : ILedgerEntryRepository
{
    public void Add(LedgerEntry entry) => db.LedgerEntries.Add(entry);
}
