using PayRail.Domain.Accounts;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Application.Abstractions.Persistence;

public interface IFundingAccountRepository
{
    Task<FundingAccount?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FundingAccount account);
}
