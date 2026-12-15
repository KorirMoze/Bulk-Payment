namespace PayRail.Domain.Ledger;

public enum LedgerEntryType
{
    ReservationHold = 0,
    DisbursementSettlement = 1,
    CompensationCredit = 2,
}
