using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

public interface ILedgerEntryRepository
{
    void Add(LedgerEntry entry);
}
