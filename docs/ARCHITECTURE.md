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

## 4. Streaming chunked ingestion (§5)

```mermaid
sequenceDiagram
    participant W as BatchIngestionWorker
    participant S as BatchIngestionService
    participant F as IFileStorage
    participant DB as PostgreSQL
    W->>DB: batches in Uploaded/Ingesting (system scope)
    W->>S: IngestAsync(batchId) in tenant scope
    S->>DB: Uploaded → Ingesting
    S->>F: OpenReadAsync (byte 0, every run)
    loop each Chunk(batch.ChunkSize) of IAsyncEnumerable rows
        S->>DB: chunk id exists? → skip
        S->>DB: BEGIN; per valid row ReserveFunds + PayoutItem + ReservationHold + PayoutItemRequestedEvent;<br/>invalid rows → Failed item; BulkImportChunk; COMMIT
    end
    S->>DB: CompleteIngestion(itemCount, reserved total from chunk rows)
```

* **Reader:** `CsvPayoutStreamReader` is a char-level RFC 4180 state machine. It handles quotes, `""`, embedded
  commas and newlines, CRLF/LF and a BOM, and yields one row at a time. Header (case-insensitive, aliases allowed):
  `recipient_identifier,amount,currency[,external_reference][,recipient_name]`. Amounts are parsed with
  `NumberStyles.Number` + `InvariantCulture`, then rounded through `Money`. A field over 4,096 chars fails the file,
  so a runaway quote cannot buffer the whole upload.
* **Malformed rows** become `Failed` items (`INVALID_ROW`) with no reservation and never stop the batch.
* **Reservations are per row** inside the chunk transaction. Each balance change gets its own `ReservationHold`
  entry with exact after-balances. The chunk commits or rolls back as a unit, the same as a single
  `ReserveFunds(chunkTotal)`.
* **Idempotency:** chunk, item, ledger and event ids are deterministic. A committed chunk is skipped. A concurrent
  duplicate fails on a primary key (`DuplicateKeyException`) and is a no-op once the chunk row is confirmed.
  `xmin` conflicts with saga consumers on the account row are retried (5 attempts, jittered).
* **Cross-chunk decisions are rebuilt on every run:** the insufficient-funds flag (loaded from existing
  `INSUFFICIENT_FUNDS` items) and the set of external references already used.
* **Insufficient funds** (open decision, default in code as `TODO(decision)`): after the first row that does not
  fit, every remaining row fails with `INSUFFICIENT_FUNDS`. Earlier reservations stay and dispatch normally.
* **Duplicate `external_reference`** within a batch: the first row keeps it, and later rows fail with
  `DUPLICATE_EXTERNAL_REFERENCE`. Without this, the partial unique index would fail the whole chunk.
* `BatchIngestionWorker` polls `Uploaded`/`Ingesting` batches. A batch stuck in `Ingesting` after a crash is
  ingested again from byte 0.
* `LocalFileStorage` keeps files on local disk. `TODO(decision)`: use blob storage for multi-instance deployments.

## 5. Outbox, broker and choreography saga (§4, §6)

```mermaid
sequenceDiagram
    participant DB as PostgreSQL
    participant OD as OutboxDispatcherWorker
    participant MB as Broker (RabbitMQ / ASB)
    participant D as PayoutDisbursementConsumer
    participant P as IPayoutProviderAdapter
    participant S as PayoutSettlementConsumer
    participant C as PayoutCompensationConsumer
    OD->>DB: claim rows FOR UPDATE SKIP LOCKED
    OD->>MB: PayoutItemRequestedEvent
    MB->>D: deliver
    D->>DB: Tx A: inbox + MarkProcessing (commit before call)
    D->>P: DisburseAsync(idempotency key = PayoutItem.Id)
    alt Settled
        D->>DB: Tx B: outbox PayoutItemSucceededEvent
    else TerminalRejection
        D->>DB: Tx B: outbox PayoutItemFailedEvent
    else Accepted
        D->>DB: attach provider ref (webhook will confirm)
    else Unknown
        D-->>DB: nothing: stays Processing → reconciliation
    end
    MB->>S: PayoutItemSucceededEvent → MarkSucceeded + SettleReservedFunds + DisbursementSettlement
    MB->>C: PayoutItemFailedEvent → MarkFailed + ReleaseReservedFunds + CompensationCredit
```

### Integration events (`PayRail.Contracts`)

Every event implements `IIntegrationEvent` and `ITenantScopedEvent` (`EventId`, `CorrelationId`,
`OccurredOnUtc`, `TenantId`). The wire type (also the routing key / ASB `Subject`) is the class name.

| Event | Staged by | Consumed by | EventId |
| :--- | :--- | :--- | :--- |
| `PayoutItemRequestedEvent` | chunk ingestion | `PayoutDisbursementConsumer` | `{batchId}:item:{line}:payout-requested` |
| `PayoutItemSucceededEvent` | disbursement (Settled), webhook, reconciliation | `PayoutSettlementConsumer` | `{payoutItemId}:succeeded` |
| `PayoutItemFailedEvent` | disbursement (TerminalRejection), webhook, reconciliation | `PayoutCompensationConsumer` | `{payoutItemId}:failed` |

Because succeeded/failed ids are deterministic per item, the same outcome staged by two sources (e.g. the sync
response and a webhook) collides on the outbox primary key and becomes a no-op.

### Consumers

* Template (§4.1): inbox row flushed first inside the transaction. A concurrent duplicate blocks on the PK and then
  gets `23505` → ack. Then load aggregates, apply domain methods, append the ledger entry, stage outbox rows, commit.
  `ConcurrencyConflictException` → clear and repeat the whole transaction (3 attempts, jittered), then throw so
  the broker redelivers.
* **Contradictions are never auto-resolved.** Success reported for a locally `Failed` item, or failure for a
  `Succeeded` item, logs a critical alert and throws `PayoutStateConflictException`. The message is retried
  until it is dead-lettered for manual review, and funds are not moved.
* `BatchFinalizerWorker` counts item statuses per `Processing` batch and calls `Finalize` once every item is
  terminal. Consumers never touch the batch row.

### Outbox dispatcher

`OutboxDispatcherWorker` → `OutboxDispatcher` (system scope): claims up to `Outbox:BatchSize` (50) rows with
`FOR UPDATE SKIP LOCKED`, publishes, sets `processed_on_utc` or increments `retry_count` + `last_error`
(truncated to 2,000 chars). At `retry_count = 10` the row is dead-lettered (critical log +
`payrail.outbox.dead_lettered` metric) and is no longer claimed. A full batch loops immediately.

### Brokers (`Messaging:Broker`)

| | RabbitMQ (local/test) | Azure Service Bus (production) |
| :--- | :--- | :--- |
| Topology | topic exchange `payrail.events`, routing key = event type | topic `payrail-events`, `Subject` = event type |
| Per consumer | quorum queue `payrail.{Consumer}` (`x-delivery-limit` 10, DLX `payrail.dlx` → `payrail.dead-letter`) | subscription named after the consumer (provisioned by IaC, `sys.Label` filter) |
| Publish | publisher confirms | `MessageId = EventId` (enable duplicate detection) |
| Failure | nack + requeue after `RedeliveryDelay` | abandon → `MaxDeliveryCount` → DLQ |

Headers carry `tenant-id` and W3C `traceparent`. `InboundMessageDispatcher` opens a DI scope per message,
sets the tenant from the event, and adds `CorrelationId`/`EventId`/`TenantId` to the logging scope and the
consumer span.

### Providers

`ChaosMockProvider` (`Providers:ChaosMock`) uses weighted Settled/Accepted/Rejected/Unknown outcomes. It honors
the idempotency key (a repeat call returns the original outcome) and secretly pays a configurable share of
Unknown outcomes, so reconciliation has something to discover.

## 6. Reconciliation (§4.3)

`PayoutReconciliationWorker` (system scope) lists items in `Processing` with `updated_on_utc` older than
`Reconciliation:StuckThreshold` (15 min, via index `(status, updated_on_utc)`). For each one,
`PayoutReconciliationService` runs in the item's tenant scope and calls `GetStatusAsync(payoutItemId)`:

| Provider state | Action |
| :--- | :--- |
| `Succeeded` | stage `PayoutItemSucceededEvent` (deterministic id; a duplicate is a no-op) |
| `Failed` | stage `PayoutItemFailedEvent` |
| `Pending` / `NotFound` / `Unknown` | nothing. Past `Reconciliation:MaxAge` (24 h, `TODO(decision)`), `IOperationalAlerts` raises a critical alert + `payrail.items.stuck_processing`. **The item is never failed automatically.** |

Events carry the batch's correlation id. `TODO(decision)`: `NotFound` after a crash between `MarkProcessing` and the
provider call could be resolved by re-sending with the same idempotency key. Until that is confirmed, it escalates.

## 7. Provider adapters & resilience (§7.3)

`Providers:Active` selects one rail: `chaos-mock` (default), `mobile-money` or `bank-transfer`. Routing and failover
across rails is Phase 2.

`MobileMoneyAdapter` and `BankTransferAdapter` share `HttpPayoutProviderAdapter`. They POST `payouts` with
`Idempotency-Key: {PayoutItem.Id}` and GET `payouts/{id}`. `TODO(decision)`: the canonical JSON shape is a
placeholder until provider schemas are confirmed.

Pipeline (`Microsoft.Extensions.Http.Resilience`, outermost first):

1. total timeout (`TotalTimeout`, 45 s)
2. retry: exponential backoff + jitter, `MaxRetryAttempts` 3. Transient = `408, 429, 500, 502, 503, 504`,
   `HttpRequestException`, attempt timeout. **A POST is retried only if it carries the idempotency key.**
3. circuit breaker on the same transient set (failure ratio 0.5, min throughput 10, break 30 s)
4. per-attempt timeout (`AttemptTimeout`, 10 s)

| Response | Classification |
| :--- | :--- |
| 2xx `settled` (with reference) / `accepted` / `rejected` | Settled / Accepted / TerminalRejection |
| 400, 404, 422 | TerminalRejection (not retried) |
| 401/403 (error log), 409, transient after retries, timeouts, resets, open circuit, unparseable 2xx | Unknown |

API tokens are never logged, and recipients are masked (`2547****5104`).
