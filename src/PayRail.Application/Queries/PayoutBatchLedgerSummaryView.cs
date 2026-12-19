namespace PayRail.Application.Queries;

/// <summary>
/// Ledger entries for one batch's items. <see cref="ReservedAmount"/> (holds − settlements − compensations) must equal
/// <see cref="InFlightAmount"/> (amounts of Pending and Processing items); <see cref="Balanced"/> says whether it does.
/// </summary>
public sealed record PayoutBatchLedgerSummaryView(
    Guid BatchId,
    string Currency,
    int HoldCount,
    decimal HoldAmount,
    int SettlementCount,
    decimal SettlementAmount,
    int CompensationCount,
    decimal CompensationAmount,
    decimal InFlightAmount)
{
    public decimal ReservedAmount => HoldAmount - SettlementAmount - CompensationAmount;

    public bool Balanced => ReservedAmount == InFlightAmount;
}
