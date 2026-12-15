using PayRail.Domain.Entities;
using PayRail.Domain.ValueObjects;

namespace PayRail.Application.Abstractions.Factories;

/// <summary>Opens funding accounts. Implemented by <c>FundingAccountFactory</c> in PayRail.Infrastructure.</summary>
public interface IFundingAccountFactory
{
    /// <summary>
    /// Opens an account. Funding (top-ups) is a Phase 2 feature (§11.4.4); the opening balance is how v1 seeds float.
    /// </summary>
    FundingAccount Open(Guid id, Guid tenantId, Money openingBalance);
}
