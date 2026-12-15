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

## 3. Persistence (PostgreSQL 17, EF Core 11 + Npgsql)

Mappings: `src/PayRail.Infrastructure/Persistence/Configurations/`. Names are `snake_case`
(`EFCore.NamingConventions`), money is `numeric(19,4)`, enums are stored as strings.

| Table | PK | Constraints & indexes | Concurrency | RLS |
| :--- | :--- | :--- | :--- | :--- |
| `funding_accounts` | `id` | `CHECK (available_balance >= 0 AND reserved_balance >= 0)`; `(tenant_id)` | `xmin` | yes |
| `payout_batches` | `id` | `(tenant_id, source_account_id, created_on_utc)`; `(status, created_on_utc)` | `xmin` | yes |
| `payout_items` | `id` | `UNIQUE (tenant_id, batch_id, line_number)`; `UNIQUE (tenant_id, batch_id, external_reference) WHERE external_reference IS NOT NULL`; `(batch_id, status)`; `(status, updated_on_utc)` | `xmin` | yes |
| `bulk_import_chunks` | `id` | `UNIQUE (tenant_id, batch_id, chunk_index)` | none | yes |
| `ledger_entries` | `id` | append-only trigger (UPDATE/DELETE/TRUNCATE rejected); `(tenant_id, account_id, occurred_on_utc)`; `(payout_item_id)` | none | yes |
| `outbox_messages` | `id` (= `EventId`) | partial `(occurred_on_utc) WHERE processed_on_utc IS NULL`; `tenant_id` column | `FOR UPDATE SKIP LOCKED` | no (system) |
| `inbox_messages` | `(message_id, consumer_name)` | `tenant_id` column | none | no (system) |

### Multi-tenancy (defense in depth)

1. **`ITenantContext`** (scoped). Set from the API key at the edge, from `TenantId` on consumed events, or
   switched to *system scope* by trusted background workers (outbox dispatcher, finalizer, reconciliation).
2. **EF Core global query filters** on every tenant-owned entity: `IsSystem || TenantId == current`.
3. **PostgreSQL RLS** (`ENABLE` + `FORCE`) on every tenant-owned table:
   `current_setting('app.tenant_id', true) IN ('*', tenant_id::text)`, for both `USING` and `WITH CHECK`.
   `TenantSessionInterceptor` runs `set_config('app.tenant_id', …)` on every connection open; `'*'` is system
   scope, and an unset value matches nothing.
4. **The app must connect as a non-superuser role** (`payrail_app`, `NOSUPERUSER NOBYPASSRLS`). Superusers bypass
   RLS. The migration grants `payrail_app` `SELECT/INSERT/UPDATE` on the mutable tables and only
   `SELECT/INSERT` on `ledger_entries`.
5. Unique indexes lead with `tenant_id`, except those keyed by globally unique ids (primary keys, inbox).

### Error translation (Application never sees EF Core/Npgsql types)

| Provider error | Application exception |
| :--- | :--- |
| SQLSTATE `23505` | `DuplicateKeyException` (with constraint name) |
| `DbUpdateConcurrencyException` (`xmin`), `40001`, `40P01` | `ConcurrencyConflictException` |

The unit of work clears the change tracker on both.
