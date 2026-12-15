using Microsoft.EntityFrameworkCore;
using PayRail.Application.Abstractions.Persistence;
using PayRail.Domain.Entities;

namespace PayRail.Infrastructure.Persistence.Repositories;

internal sealed class FundingAccountRepository(PayRailDbContext db) : IFundingAccountRepository
{
    public Task<FundingAccount?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.FundingAccounts.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(FundingAccount account) => db.FundingAccounts.Add(account);
}
