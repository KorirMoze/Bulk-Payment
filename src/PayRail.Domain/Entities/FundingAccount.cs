using PayRail.Domain.Common;
using PayRail.Domain.ValueObjects;

namespace PayRail.Domain.Entities;

/// <summary>
/// A tenant's disbursement float (§3.2). Opened by <c>FundingAccountFactory</c> (PayRail.Infrastructure/Factories);
/// balances change only through <see cref="Services.FundingAccountService"/>, which keeps
/// <c>AvailableBalance &gt;= 0</c> and <c>ReservedBalance &gt;= 0</c>.
/// </summary>
public sealed class FundingAccount : ITenantOwned
{
    internal FundingAccount()
    {
        Currency = string.Empty;
    }

    public Guid Id { get; internal init; }

    public Guid TenantId { get; internal init; }

    public string Currency { get; internal init; }

    public decimal AvailableBalance { get; internal set; }

    public decimal ReservedBalance { get; internal set; }

    /// <summary>PostgreSQL <c>xmin</c> optimistic-concurrency token.</summary>
    public uint Version { get; private set; }

    public Money Available => new(AvailableBalance, Currency);

    public Money Reserved => new(ReservedBalance, Currency);
}
