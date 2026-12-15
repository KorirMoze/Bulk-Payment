using PayRail.Application.Abstractions.Factories;
using PayRail.Domain.Entities;
using PayRail.Domain.Exceptions;
using PayRail.Domain.ValueObjects;

namespace PayRail.Infrastructure.Factories;

public sealed class FundingAccountFactory : IFundingAccountFactory
{
    public FundingAccount Open(Guid id, Guid tenantId, Money openingBalance)
    {
        if (id == Guid.Empty)
        {
            throw new DomainException("Account id is required.");
        }

        if (tenantId == Guid.Empty)
        {
            throw new DomainException("Tenant id is required.");
        }

        if (openingBalance.Amount < 0m)
        {
            throw new DomainException("Opening balance cannot be negative.");
        }

        return new FundingAccount
        {
            Id = id,
            TenantId = tenantId,
            Currency = openingBalance.Currency,
            AvailableBalance = openingBalance.Amount,
        };
    }
}
