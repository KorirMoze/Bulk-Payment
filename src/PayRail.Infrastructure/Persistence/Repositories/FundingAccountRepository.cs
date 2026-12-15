using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Accounts;
using PayRail.Domain.Ingestion;
using PayRail.Domain.Ledger;
using PayRail.Domain.Payouts;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class FundingAccountRepository(PayRailDbContext db) : IFundingAccountRepository
{
    public Task<FundingAccount?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.FundingAccounts.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(FundingAccount account) => db.FundingAccounts.Add(account);
}
