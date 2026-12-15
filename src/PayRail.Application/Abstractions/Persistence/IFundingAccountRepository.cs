using PayRail.Domain.Entities;

namespace PayRail.Application.Abstractions.Persistence;

public interface IFundingAccountRepository
{
    Task<FundingAccount?> GetAsync(Guid id, CancellationToken cancellationToken);

    void Add(FundingAccount account);
}
