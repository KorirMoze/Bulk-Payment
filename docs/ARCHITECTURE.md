# PayRail.BulkPayoutEngine — Architecture

> Living document. Keep it in sync with the code (AGENTS.md §10.3): update it whenever events, tables,
> endpoints or resilience policies change.

## 1. Decisions log

| Date | Decision | Notes |
| :--- | :--- | :--- |
| 2026-12-15 | Target **.NET 11** (SDK 11.0.101, pinned in `global.json`). | Supersedes the original .NET 10 target. |
| 2026-12-15 | **Multi-tenant from v1** (§11.6.1). | `tenant_id` on every table, EF Core global query filters, PostgreSQL RLS. |
| 2026-12-15 | `IdempotentShield.AspNetCore` is an **in-repo project**. | No such package exists on nuget.org; same name so a package can replace it. |
| 2026-12-15 | Tests run on **Microsoft.Testing.Platform** (xunit.v3). | VSTest is no longer supported by `dotnet test` on .NET 10+ SDKs. |

## 2. Domain model

```mermaid
classDiagram
    class FundingAccount {
      Guid Id
      Guid TenantId
      string Currency
      decimal AvailableBalance
      decimal ReservedBalance
      uint Version (xmin)
      ReserveFunds(Money)
      SettleReservedFunds(Money)
      ReleaseReservedFunds(Money)
    }
    class PayoutBatch {
      Guid Id
      Guid TenantId
      Guid SourceAccountId
      BatchStatus Status
      int ChunkSize
      StartIngestion()
      CompleteIngestion(int, Money)
      Finalize(int, int, DateTime)
    }
    class PayoutItem {
      Guid Id = DeterministicId(batch:item:line)
      Guid BatchId
      Guid AccountId
      Money Amount
      PayoutStatus Status
      MarkProcessing()
      MarkSucceeded(ref)
      MarkFailed(code, reason)
    }
    class LedgerEntry {
      <<append-only>>
      LedgerEntryType EntryType
      decimal AvailableBalanceAfter
      decimal ReservedBalanceAfter
    }
    PayoutBatch "1" ..> "*" PayoutItem : BatchId (no navigation)
    FundingAccount "1" ..> "*" LedgerEntry : AccountId
    PayoutItem "1" ..> "1..3" LedgerEntry : PayoutItemId
```

* `Money` is a value object rounded to the currency's minor units from `CurrencyRegistry`
  (KES/USD = 2, UGX = 0) with `MidpointRounding.AwayFromZero`.
* `PayoutItem.AccountId` is denormalized from the batch so saga consumers never read the batch row.
* `LedgerEntry.Id = DeterministicId("{payoutItemId}:ledger:{type}")`: the primary key itself prevents a second
  hold, settlement or compensation for the same item.

### State machines

```mermaid
stateDiagram-v2
    direction LR
    state "PayoutBatch" as B {
      [*] --> Uploaded
      Uploaded --> Ingesting : StartIngestion
      Ingesting --> Processing : CompleteIngestion
      Processing --> Completed : Finalize (all ok)
      Processing --> PartiallyFailed : Finalize (some failed)
      Processing --> Failed : Finalize (all failed)
    }
```

```mermaid
stateDiagram-v2
    direction LR
    [*] --> Pending
    Pending --> Processing : MarkProcessing (before provider call)
    Processing --> Succeeded : MarkSucceeded
    Processing --> Failed : MarkFailed (terminal rejection)
    Pending --> Failed : MarkFailed (validation)
    Processing --> Processing : Unknown outcome → reconciliation
```
