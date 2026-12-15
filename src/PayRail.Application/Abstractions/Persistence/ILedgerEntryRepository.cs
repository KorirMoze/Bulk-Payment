using PayRail.Domain.Batches;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;

namespace PayRail.Application.Abstractions.Persistence;

public interface ILedgerEntryRepository
{
    void Add(LedgerEntry entry);
}
