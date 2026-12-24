# AGENTS.md — PayRail.BulkPayoutEngine

> **Purpose:** This is the engineering specification for AI coding agents and contributors building **PayRail.BulkPayoutEngine** (.NET 11). Follow every invariant, naming convention, schema rule, and verification gate here. If this document conflicts with the code, stop and raise the conflict before going further. Do not quietly pick one side.

---

## 1. System Overview & Architectural Principles

**PayRail.BulkPayoutEngine** is a distributed, crash-safe bulk disbursement engine with an append-only ledger. It is built on **.NET 11**, **PostgreSQL**, **Redis**, and a message broker behind `IMessageBrokerPublisher`: **RabbitMQ** for local and test environments, **Azure Service Bus** in production. It uses **`IdempotentShield.AspNetCore`** at the HTTP/webhook edge.

### Core Principles
1. **Plain entities, rules in domain services and factories:**
   - Entities (`PayRail.Domain/Entities/`) are only the class: properties, no behavior. Their setters are `internal`, so code outside the Domain (and the Infrastructure factories) can read state but never change it directly.
   - Business rules, state transitions, balance math, and currency invariants live in **domain services** (`PayRail.Domain/Services/`, plain static classes): `FundingAccountService` (`ReserveFunds`, `SettleReservedFunds`, `ReleaseReservedFunds`, `CanReserve`), `PayoutItemStateService` (`MarkProcessing`, `MarkSucceeded`, `MarkFailed`, `AttachProviderReference`), `PayoutBatchStateService` (`StartIngestion`, `CompleteIngestion`, `Finalize`), plus the `Money` value object. State changes only through these intent-revealing methods, called as `PayoutItemStateService.MarkFailed(item, code, reason, at)`.
   - **Entities do not create themselves.** Each entity has an `internal` constructor and no static `Create`/`Open`/`Record` methods. Creation, with its checks and deterministic ids (§5.2), lives in entity factories: interfaces in `PayRail.Application/Abstractions/Factories/` (`IPayoutItemFactory`, `IPayoutBatchFactory`, `IFundingAccountFactory`, `ILedgerEntryFactory`, `IBulkImportChunkFactory`), implementations in `PayRail.Infrastructure/Factories/`. `PayRail.Domain` grants `InternalsVisibleTo` to `PayRail.Infrastructure` only, so no other code can construct an entity.
2. **Explicit command/query handlers (no MediatR, no AutoMapper):**
   - Define `ICommandHandler<TCommand, TResult>` and `IQueryHandler<TQuery, TResult>`. Implement them as plain classes with constructor injection and register them explicitly in DI.
   - Keep control flow, stack traces, and dependencies explicit. Map with hand-written code.
3. **Local ACID transactions + transactional outbox/inbox:**
   - Every state change (`FundingAccount`, `PayoutBatch`, `PayoutItem`, `LedgerEntry`, `BulkImportChunk`), the `InboxMessage` row that deduplicates it, and the `OutboxMessage` rows it produces are saved in the **same** PostgreSQL transaction.
   - Only `OutboxDispatcherWorker` calls `IMessageBrokerPublisher.PublishAsync(...)`. Endpoints, handlers, and consumers never publish directly.
4. **Defense-in-depth idempotency & crash recovery:**
   - Assume that network retries, duplicate broker deliveries, concurrent HTTP requests, and worker crashes partway through a file will all happen.
   - Guard at three layers:
     1. **Edge:** `IdempotentShield.AspNetCore`: a Redis Lua `IN_PROGRESS` lock, a SHA-256 check of the payload, and HMAC-SHA256 webhook verification.
     2. **Application:** deterministic IDs (`DeterministicId`, §5.2) for chunks, payout items, and outbox `EventId`s, plus an inbox/chunk existence check before every state change.
     3. **Database:** unique indexes, composite primary keys on `inbox_messages`, `CHECK` constraints on balances, and `xmin` optimistic concurrency tokens.
5. **Never pay twice; never release funds for a payout that may have gone out.** An unclear provider outcome (timeout, connection reset, `5xx` after the request was sent) is **not** a failure. See §4.2.

---

## 2. Solution Layout & Dependency Rules

```text
PayRail.BulkPayoutEngine/
├── AGENTS.md
├── Directory.Packages.props                  # Central Package Management (CPM)
├── Directory.Build.props                     # Nullable enable, ImplicitUsings, TreatWarningsAsErrors
├── docker-compose.yml                        # Postgres 17, Redis 7, RabbitMQ 4, Seq / OTel collector
├── docs/
│   └── ARCHITECTURE.md                       # Architecture, Mermaid diagrams, trade-offs
├── src/
│   ├── PayRail.Contracts/                    # Immutable integration event records & shared primitives
│   ├── PayRail.Domain/                       # Entities/, Enums/, Extensions/, ValueObjects/, Exceptions/, Common/
│   ├── PayRail.Application/                  # Handlers, chunk processor, saga consumers, ports
│   ├── PayRail.Infrastructure/               # EF Core (Npgsql), outbox worker, Redis, broker, provider adapters
│   ├── PayRail.Api/                          # Web process: controllers, contract DTOs, IdempotentShield, ProblemDetails
│   ├── PayRail.Worker/                       # Background process: ingestion, outbox, saga consumers, reconciliation, finalizer
│   └── IdempotentShield.AspNetCore/          # In-repo edge idempotency + HMAC webhook verification (no public package)
└── tests/
    ├── PayRail.Domain.Tests/                 # Pure unit tests (no mocks, no DB); builds entities with the Infrastructure factories
    ├── PayRail.Application.Tests/            # Handlers, streaming parser, saga consumers (fakes for ports)
    └── PayRail.IntegrationTests/             # xUnit + Testcontainers (PostgreSQL, Redis, RabbitMQ)
```

### Project Reference Matrix (enforced)
| Project | May reference |
| :--- | :--- |
| `PayRail.Contracts` | Nothing |
| `PayRail.Domain` | Nothing (no EF Core, ASP.NET Core, JSON, or broker packages) |
| `PayRail.Application` | `Domain`, `Contracts`, `Microsoft.Extensions.Logging.Abstractions` |
| `PayRail.Infrastructure` | `Application`, `Domain`, `Contracts` |
| `PayRail.Api` | `Application`, `Infrastructure`, `Contracts`, `IdempotentShield.AspNetCore` |
| `PayRail.Worker` | `Application`, `Infrastructure` (no ASP.NET Core, no HTTP endpoints) |

**Two processes.** `PayRail.Api` handles HTTP only. It writes batches and outbox rows and never runs background work. `PayRail.Worker` runs every `BackgroundService`: ingestion, outbox dispatcher, saga consumers, reconciliation and finalizer. They share the database and the uploaded-file store. Each background job has an `Enabled` switch, so worker deployments can be split by job. Every job must stay safe to run as several copies at once (§1.4).

**Consequence:** `Application` must not reference EF Core or Npgsql types (`DbUpdateException`, `DbUpdateConcurrencyException`, `ChangeTracker`, `PostgresException`). `Application` defines ports such as `IUnitOfWork` and the exceptions `ConcurrencyConflictException` and `DuplicateKeyException`. `Infrastructure` translates provider errors into them: SQLSTATE `23505` becomes `DuplicateKeyException`, and an `xmin` conflict becomes `ConcurrencyConflictException`. The unit-of-work implementation clears the change tracker.

**One interface per file.** An interface never shares a file with its implementation, and each implementation has its own file. Ports go in `PayRail.Application/Abstractions/`, implementations in the project that owns them. Background services depend on their own interface (`IBatchIngestionWorkerService`), not on the concrete class.

---

## 3. Domain Model & State Machines

> The methods listed under each entity below are implemented in the domain services (§1.1), which take the entity as their first argument. For example, `FundingAccount.ReserveFunds(amount)` here means `FundingAccountService.ReserveFunds(account, amount)`. Creation methods (`Create`, `Record`, `Open`) are the entity factories.

### 3.1 `Money` (Value Object)
- `Money(decimal Amount, string Currency)`. `Currency` is an ISO-4217 code, normalized to uppercase (`"KES"`, `"UGX"`, `"USD"`).
- Amounts are rounded to the currency's minor units with `MidpointRounding.AwayFromZero`: KES/USD = 2, UGX = 0. Get the minor units from a single `CurrencyRegistry`, never from a hard-coded `2`.
- Arithmetic and comparison between different currencies throws `DomainException`.
- Every domain method below that takes money takes `Money`, not a `decimal` and `string` pair.

### 3.2 `FundingAccount` (Aggregate Root)
- **Fields:** `Guid Id`, `string Currency`, `decimal AvailableBalance`, `decimal ReservedBalance`, `uint Version` (`xmin`).
- **Invariants:** `AvailableBalance >= 0` and `ReservedBalance >= 0` at all times. Each operation requires `amount > 0` and `amount.Currency == Currency`.
- **Methods:**
  - `ReserveFunds(Money amount)`: requires `AvailableBalance >= amount`. Moves the amount from available to reserved.
  - `SettleReservedFunds(Money amount)`: requires `ReservedBalance >= amount`. Decreases reserved (the money has left the system).
  - `ReleaseReservedFunds(Money amount)`: requires `ReservedBalance >= amount`. Moves the amount from reserved back to available (compensation).

### 3.3 `PayoutBatch` (Aggregate Root)
- **States (`BatchStatus`):** `Uploaded` → `Ingesting` → `Processing` → `Completed` | `PartiallyFailed` | `Failed`.
- **Fields:** `Guid Id`, `Guid SourceAccountId`, `string FileName`, `string StorageKey`, `string Currency`, `int ChunkSize`, `BatchStatus Status`, `DateTime CreatedOnUtc`, `DateTime? CompletedOnUtc`, `uint Version` (`xmin`).
- **Items are not loaded through the batch.** `PayoutItem` is its own aggregate and holds `BatchId`. Batches can hold hundreds of thousands of items, so the batch must not hold an `Items` collection or update a running total on every insert. That would load the whole batch into memory and create a hot row that every item update fights over.
- A batch has a single currency, which must equal the source account's currency. Multi-currency batches are out of scope.
- **Methods:**
  - `StartIngestion()`: `Uploaded` → `Ingesting`.
  - `CompleteIngestion(int itemCount, Money total)`: `Ingesting` → `Processing`. Records `ExpectedItemCount` and `TotalAmount`.
  - `Finalize(int succeeded, int failed)`: `Processing` → `Completed` (all succeeded), `PartiallyFailed` (some failed), or `Failed` (all failed). Call it only when `succeeded + failed == ExpectedItemCount`.
  - Any transition from a terminal state throws `DomainException`.
- **Finalization** is done by a `BatchFinalizer` background job. It counts item statuses and calls `Finalize`. Item consumers never touch the batch row.
- `ChunkSize` is stored when the batch is created and never changes, so chunk IDs stay stable when a crashed run is repeated.
- **Status history:** creating the batch and every transition append one `payout_batch_status_changes` row (`from_status`, `to_status`, short `reason`) through `IPayoutBatchStatusChangeFactory`, in the same transaction as the change. Call it right after the `PayoutBatchStateService` method. The table is append-only, like `ledger_entries`, and is read through `GET /api/v1/payout-batches/{id}/status-history`.

### 3.4 `PayoutItem` (Aggregate Root)
- **Fields:** `Guid Id`, `Guid BatchId`, `int LineNumber` (1-based data-row index, header excluded), `string RecipientIdentifier` (MSISDN or account number), `decimal Amount` + `string Currency` (two plain columns; read-only `Money Money` helper, not mapped), `string? ExternalReference`, `string? ProviderReference`, `string? FailureCode`, `string? FailureReason`, `PayoutStatus Status`, `uint Version` (`xmin`).
- **States (`PayoutStatus`):**
  - `Pending` → `Processing` (`MarkProcessing()`, before calling the provider)
  - `Processing` → `Succeeded` (`MarkSucceeded(providerReference)`, settlement confirmed)
  - `Processing` → `Failed` (`MarkFailed(code, reason)`, the provider rejected it terminally)
  - `Pending` → `Failed` (`MarkFailed(code, reason)`, rejected by validation before dispatch)
- **Forbidden transitions (throw `DomainException`):** any transition out of `Succeeded` or `Failed`, and `Pending` → `Succeeded`.
- An unclear provider outcome leaves the item in `Processing`. Reconciliation resolves it (§4.2).

### 3.5 `LedgerEntry` (Immutable Audit Entity)
- **Entry types (`LedgerEntryType`):** `ReservationHold`, `DisbursementSettlement`, `CompensationCredit`.
- **Fields:** `Id`, `AccountId`, `PayoutItemId`, `EntryType`, `Amount`, `Currency`, `AvailableBalanceAfter`, `ReservedBalanceAfter`, `Description`, `OccurredOnUtc`.
- Exactly one entry is appended for each balance change, in the same transaction as that change:
  - `ReservationHold`: one per item during chunk ingestion (§5.3).
  - `DisbursementSettlement`: on success.
  - `CompensationCredit`: on failure.
- `ledger_entries` is append-only. Never `UPDATE` or `DELETE` it. Enforce this in the database with a trigger that rejects `UPDATE`/`DELETE`, or revoke those privileges from the application role.
- Each `FundingAccount` must always reconcile: `sum(holds) − sum(settlements) − sum(compensations) == ReservedBalance`. An integration test asserts this.

---

## 4. Choreography Saga & Event Contracts

All integration events (in `PayRail.Contracts`) implement:
```csharp
public interface IIntegrationEvent
{
    Guid EventId { get; }
    Guid CorrelationId { get; }
    DateTime OccurredOnUtc { get; }
}
```

### 4.1 Consumer template (every consumer)
In **one** transaction:
1. Insert an `InboxMessage` (`MessageId = EventId`, `ConsumerName = nameof(Consumer)`). If that raises `DuplicateKeyException`, acknowledge the message and return.
2. Load the aggregates, call the domain methods, append the `LedgerEntry` if there is one, and stage any outbox rows.
3. Commit.

On `ConcurrencyConflictException`, clear tracked state and repeat the whole transaction up to 3 times, then let the broker redeliver. This applies to **every** consumer, not just compensation.

### 4.2 Event flow
1. **`PayoutItemRequestedEvent`**: staged during chunk ingestion. Consumed by **`PayoutDisbursementConsumer`**:
   - Transaction A: inbox insert, `MarkProcessing()`, commit. This happens before any external call, so concurrent workers cannot send the same payout twice.
   - Call `IPayoutProviderAdapter.DisburseAsync(...)` with **`PayoutItem.Id` as the provider idempotency key**. Retries must not create a second payout at the provider.
   - Transaction B, based on the classified result:
     - `Settled`: stage `PayoutItemSucceededEvent`.
     - `Accepted` (the provider settles asynchronously): stage nothing. The item stays `Processing` until the webhook arrives.
     - `TerminalRejection` (e.g., invalid MSISDN): stage `PayoutItemFailedEvent`.
     - `Unknown` (timeout, connection reset, or `5xx` after the request was sent, with resilience retries exhausted): stage nothing. The item stays `Processing`, and reconciliation handles it.
   - **Never** stage `PayoutItemFailedEvent` for an `Unknown` outcome. Releasing funds for a payout that may have gone out causes double payment.
2. **`PayoutItemSucceededEvent`**: staged by the disbursement consumer, the verified webhook handler, or reconciliation. Consumed by **`PayoutSettlementConsumer`**: `MarkSucceeded(providerReference)`, `SettleReservedFunds(amount)`, and a `DisbursementSettlement` ledger entry.
3. **`PayoutItemFailedEvent`**: consumed by **`PayoutCompensationConsumer`**: `MarkFailed(code, reason)`, `ReleaseReservedFunds(amount)`, and a `CompensationCredit` ledger entry.

### 4.3 Webhooks & reconciliation
- **Webhook handler** (after HMAC verification): in one transaction, insert an inbox row keyed by the provider's event ID, then stage the matching succeeded or failed event. Never call domain methods or publish from the endpoint.
- **`PayoutReconciliationWorker`** (`BackgroundService`): for items stuck in `Processing` longer than a configurable threshold, it calls `IPayoutProviderAdapter.GetStatusAsync(payoutItemId)` and stages a succeeded or failed event. If the status is still unknown after the maximum age, it raises an alert for manual review. It never fails the item automatically.

---

## 5. Streaming Chunked Bulk Ingestion & Crash Safety

### 5.1 Streaming
- Never buffer the whole file. `IBulkPayoutStreamReader.StreamRowsAsync(Stream, CancellationToken)` returns `IAsyncEnumerable<BulkPayoutCsvRow>`.
- Group rows with `System.Linq.AsyncEnumerable` (`.Chunk(batch.ChunkSize)`, default 500).
- Parse amounts with `NumberStyles.Number` and `CultureInfo.InvariantCulture`, then normalize them through `Money` (currency minor units, §3.1).
- A malformed row becomes a `PayoutItem` created directly in `Failed` (`FailureCode = "INVALID_ROW"`), with no funds reserved. Malformed rows never stop the batch.

### 5.2 Deterministic identifiers (`DeterministicId`)
- `DeterministicId.Create(string key)`: take the first 16 bytes of `SHA256(UTF8(key))` and set the RFC 9562 version-8 and variant bits.
- Keys:
  - Chunk: `"{batchId:D}:chunk:{chunkIndex}"`
  - PayoutItem: `"{batchId:D}:item:{lineNumber}"`
  - Requested event: `"{batchId:D}:item:{lineNumber}:payout-requested"`
  - Succeeded/failed events: `"{payoutItemId:D}:succeeded"` and `"{payoutItemId:D}:failed"`

### 5.3 Per-chunk transaction
1. If a `BulkImportChunk` with `chunkId` exists, log it and skip the chunk.
2. In one transaction: `account.ReserveFunds(chunkTotal)` for the valid rows, then add the deterministic `PayoutItem`s, one `ReservationHold` ledger entry per valid item, the deterministic `PayoutItemRequestedEvent` outbox rows, and the `BulkImportChunk` row.
3. Treat `DuplicateKeyException` as an idempotent no-op: another worker or an earlier run already committed this chunk.
4. Clear tracked state after each commit.
5. After the last chunk, call `batch.CompleteIngestion(...)`.

---

## 6. PostgreSQL Schema & EF Core Configuration

Mappings live in `PayRail.Infrastructure/Persistence/Configurations/` as `IEntityTypeConfiguration<T>`. Table and column names are `snake_case`. Money columns are `numeric(19,4)`.

| Table | Primary Key | Mandatory Constraints & Indexes | Concurrency |
| :--- | :--- | :--- | :--- |
| `funding_accounts` | `id` (`ValueGeneratedNever`) | `CHECK (available_balance >= 0 AND reserved_balance >= 0)` | `xmin` → `uint Version` |
| `payout_batches` | `id` (`ValueGeneratedNever`) | Index `(source_account_id, created_on_utc)` | `xmin` → `uint Version` |
| `payout_items` | `id` (`ValueGeneratedNever`) | `UNIQUE (batch_id, line_number)`; `UNIQUE (batch_id, external_reference) WHERE external_reference IS NOT NULL`; index `(batch_id, status)`; index `(status, updated_on_utc)` for reconciliation | `xmin` → `uint Version` |
| `bulk_import_chunks` | `id` (`ValueGeneratedNever`) | `UNIQUE (batch_id, chunk_index)` | None |
| `outbox_messages` | `id` (= `EventId`, `ValueGeneratedNever`) | Columns: `type`, `payload` (`jsonb`), `occurred_on_utc`, `processed_on_utc`, `retry_count`, `last_error` (truncated to 2,000 chars). Partial index `(occurred_on_utc) WHERE processed_on_utc IS NULL` | `FOR UPDATE SKIP LOCKED` |
| `inbox_messages` | Composite `(message_id, consumer_name)` | Single processing per consumer | None |
| `ledger_entries` | `id` (`ValueGeneratedNever`) | Append-only (trigger/privileges, §3.5); index `(account_id, occurred_on_utc)` | None |
| `payout_batch_status_changes` | `id` (`ValueGeneratedNever`, UUIDv7) | Append-only (trigger, §3.3); index `(tenant_id, batch_id, occurred_on_utc)`; FK `batch_id` → `payout_batches` | None (written with its transition, which `xmin` guards) |

### Outbox dispatcher
`OutboxDispatcherWorker` (`BackgroundService`) claims rows in a transaction, with a configurable batch size (default 50):
```sql
SELECT * FROM outbox_messages
WHERE processed_on_utc IS NULL AND retry_count < 10
ORDER BY occurred_on_utc
LIMIT @batchSize
FOR UPDATE SKIP LOCKED
```
On a successful publish it sets `processed_on_utc`. On failure it increments `retry_count` and records `last_error`. Rows that reach `retry_count = 10` are dead-lettered and trigger an alert. Delivery is at-least-once and ordering is not guaranteed, so consumers must be idempotent (§4.1).

---

## 7. API Edge, Resilience & Observability

1. **Thin controllers (`PayRail.Api/Controllers/`, `[ApiController]`):**
   - Read `Idempotency-Key`, `X-Correlation-Id` (generate one if it is missing), route parameters, and request DTOs (`PayRail.Api/Contracts/`), map them by hand to a command or query, pass it straight to a handler, and map the result to a response DTO. No business logic in controllers.
   - Mark guarded actions with `[RequireIdempotencyKey]` or `[RequireWebhookSignature]` (`IdempotentShield.AspNetCore`).
   - Use RFC 9457 `ProblemDetails` for errors:
     - `400`: request validation.
     - `404`: missing aggregate.
     - `409`: concurrency conflict or idempotency key in progress.
     - `422`: `DomainException`.
2. **Edge idempotency & webhook security (`IdempotentShield.AspNetCore`):**
   - Idempotency on `POST /api/v1/payout-batches` and `POST /api/v1/payout-batches/upload`.
   - HMAC-SHA256 signature check with timestamp replay protection (at most 5 minutes of skew) on `POST /api/v1/webhooks/providers/{providerCode}`.
3. **Provider adapters (`PayRail.Infrastructure/Providers/`):**
   - `IPayoutProviderAdapter` exposes `DisburseAsync` and `GetStatusAsync`. Adapters: `MobileMoneyAdapter`, `BankTransferAdapter`, and a configurable `ChaosMockProvider` for local and test runs.
   - Configure `Microsoft.Extensions.Http.Resilience` with exponential backoff, jitter, and a circuit breaker for `408`, `429`, `500`, `502`, `503`, `504`. Retry disbursement calls only when they carry the provider idempotency key (§4.2).
   - Classify each result as `Settled`, `Accepted`, `TerminalRejection`, or `Unknown`. Do not retry terminal rejections.
4. **Observability:**
   - Propagate `CorrelationId` through `ILogger.BeginScope(...)`, OpenTelemetry traces and metrics, and every integration event.
   - Never log signing secrets, API tokens, or unmasked recipient PII (mask MSISDNs and account numbers, e.g., `2547****5104`).

---

## 8. Prohibited Anti-Patterns

- **DO NOT** add `MediatR` or `AutoMapper`.
- **DO NOT** use `DateTime.Now`, `DateTimeOffset.Now`, or `DateTime.UtcNow` directly in domain or application code. Inject `TimeProvider`.
- **DO NOT** leave public setters on domain state.
- **DO NOT** use `Task.Run` in controllers or consumers.
- **DO NOT** catch `Exception` without structured logging and then either rethrowing or recording failure state.
- **DO NOT** use `float` or `double` for money, fees, or balances.
- **DO NOT** publish to the broker outside `OutboxDispatcherWorker`.
- **DO NOT** release reserved funds for a payout whose outcome is unknown.

---

## 9. Verification & Testing Gates

Before marking any feature or PR complete, run these and confirm they pass. The integration tests need Docker.
```bash
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

### Required test coverage
1. **`PayRail.Domain.Tests`:**
   - Valid and invalid transitions for `PayoutBatch` and `PayoutItem`.
   - `FundingAccount` reserve, settle, and release; currency mismatch; zero and negative amounts.
   - `Money` rounding per currency (KES vs. UGX).
2. **`PayRail.Application.Tests`:**
   - `CsvPayoutStreamReader`: malformed rows, quoted fields, rounding, cancellation.
   - `PayoutDisbursementConsumer`: each result classification. An `Unknown` result must not stage a failed event.
3. **`PayRail.IntegrationTests`** (Testcontainers: PostgreSQL, Redis, RabbitMQ):
   - **Outbox dispatcher:** batch claiming under concurrent workers (no row published twice in one claim), retry increment, `last_error` truncation.
   - **Mid-file crash recovery:** process the first N chunks, simulate a crash, rerun from byte 0. `payout_items` count, `ReservedBalance`, `ledger_entries` count, and `outbox_messages` count must equal those of one clean run.
   - **Concurrent compensation:** deliver duplicate `PayoutItemFailedEvent`s concurrently (`Task.WhenAll`). `AvailableBalance` is credited **once**, and there is **one** `CompensationCredit` row.
   - **HTTP edge idempotency:** send 10 concurrent `POST /api/v1/payout-batches` requests with the same `Idempotency-Key`. Exactly one batch is created and funds are reserved once. Each response is either the original `202` replayed (same body) or `409` (still in progress).
   - **Ledger reconciliation:** after each scenario above, the invariant in §3.5 holds.

---

## 10. Agent Execution Protocol

1. **Read first:** inspect the existing solution, `Directory.Packages.props`, and `docs/ARCHITECTURE.md` before creating files.
2. **Vertical slices, in order:** Domain → EF configurations & migrations → chunk ingestion → outbox & saga consumers → reconciliation → API controllers → Testcontainers suite. Each slice must build and pass its tests before the next starts.
3. **Keep docs in sync:** update `docs/ARCHITECTURE.md` whenever you add events, tables, endpoints, or resilience policies.
4. **Stop and ask only when blocked:** ask concise questions when provider payload schemas or business rules are ambiguous. The open decisions below count as blocked: implement the stated default and mark it `// TODO(decision):`.

### Open decisions (defaults until confirmed)
| Decision | Default |
| :--- | :--- |
| Insufficient funds partway through a file (earlier chunks already reserved) | Stop ingestion, mark the remaining rows `Failed` (`INSUFFICIENT_FUNDS`), and keep the existing reservations so they dispatch normally. |
| Fees/charges per payout | None in v1. |
| Maximum time in `Processing` before manual review | 24 hours. |
| Reservation granularity when funds run short | Stop at the first shortfall (the row above). **Alternative to weigh:** reserve per item, as Mojaloop's position handler does: fail only the rows that don't fit and keep reserving later, smaller rows. More gets paid, but the outcome is harder for the uploader to predict, and it depends on row order. Changes only `BatchIngestionService.Decide` and its `RunState` flag. |

---

## 11. Phase 2 Feature Roadmap

> **Rules for agents:** Do not start Phase 2 work until all v1 slices (§10.2) pass the gates in §9, unless the user asks for a specific feature. Each feature is its own vertical slice and must keep every invariant in §1–§8. **Exception: multi-tenancy (§11.5.1).** If the product will serve more than one organization, build it before v1's schema is finalized, because it touches every table.

### 11.1 Delivery order
| Tier | Features |
| :--- | :--- |
| **A: before money moves** (no saga/ledger changes) | Maker-checker approval, dry-run preview, cross-batch duplicate detection, recipient name verification |
| **B: recovery & integration** | Retry failed items, client webhooks |
| **C: money & compliance** | Fees, limits, sanctions screening, top-ups, statements & reconciliation |
| **D: operations** | Scheduling, pause/resume/cancel, provider routing & failover, recipient address book, ops dashboard |
| **E: platform** | Multi-tenancy, roles & audit trail, recipient SMS, Excel uploads |

### 11.2 Tier A: Pre-disbursement controls

#### 11.2.1 Maker-checker approval
- **`BatchStatus` changes to:** `Uploaded` → `Validating` → `PendingApproval` → `Approved` → `Ingesting` → `Processing` → terminal. Also `PendingApproval` → `Rejected` (terminal).
- `Validating` parses the file and runs the checks in §11.2.2–§11.2.4. **No funds are reserved before `Approved`.**
- **New methods:** `SubmitForApproval()`, `Approve(Guid approverId, DateTime at)`, `Reject(Guid approverId, string reason)`.
- **Rules:**
  - The approver must not be the uploader (`DomainException`).
  - Batches whose total is at or above `ApprovalPolicy.DualApprovalThreshold` need two distinct approvers.
  - Approval re-checks the account balance. If the total exceeds `AvailableBalance`, approval fails with a `ProblemDetails` error instead of failing partway through ingestion.
- **Table:** `batch_approvals` (`id`, `batch_id`, `approver_id`, `decision`, `reason`, `decided_on_utc`), with `UNIQUE (batch_id, approver_id)`.
- **Endpoints:** `POST /api/v1/payout-batches/{id}/approve` and `POST /api/v1/payout-batches/{id}/reject`, both idempotent.

#### 11.2.2 Dry-run preview
- `POST /api/v1/payout-batches/preview` (multipart) streams the file through the same `IBulkPayoutStreamReader` and validators as real ingestion.
- Returns the valid and invalid row counts, total amount, estimated fees (§11.4.1), duplicate warnings (§11.2.3), name mismatches (§11.2.4), and the first 100 row errors with line numbers.
- **It saves nothing.** No batch, no reservation, no outbox rows. Validation logic is shared with ingestion, never copied.

#### 11.2.3 Cross-batch duplicate detection
- During `Validating`, flag any row whose `(source_account_id, recipient_identifier, amount)` matches an item in another batch created within `DuplicatePolicy.WindowDays` (default 7).
- Also flag an exact file re-upload: the same SHA-256 of the file contents, `payout_batches.file_hash`, against the same account within the window.
- **Flags are warnings shown to the approver, not automatic rejections.** The approver may exclude flagged rows before approving (`excluded = true` on the item, with no reservation).
- **Index:** `payout_items (recipient_identifier, amount, created_on_utc)`.

#### 11.2.4 Recipient name verification
- **Port:** `IRecipientLookup.LookupAsync(recipientIdentifier, channel)`, which returns the registered name or `NotFound`. It is implemented per provider: M-Pesa account name lookup, or a bank account validation API.
- Compare the result with the file's `RecipientName` using a normalized fuzzy match (case- and order-insensitive, Jaro-Winkler score of at least `NameMatchPolicy.Threshold`).
- Store `verified_name` and `name_match_score` on `payout_items`. Mismatches and not-found results are shown to the approver.
- **Lookups are rate-limited and cached in Redis for 24 hours.** Never log the full name together with the full MSISDN (§7.4).

### 11.3 Tier B: Recovery & integration

#### 11.3.1 Retry failed items
- `POST /api/v1/payout-batches/{id}/retry-failed` creates a **new** batch with `parent_batch_id = id`, containing only items in `Failed` whose `FailureCode` is retryable.
- Non-retryable codes (`INVALID_ROW`, `INVALID_RECIPIENT`, `SANCTIONS_HIT`) are excluded.
- The new batch goes through maker-checker approval like any other.
- New item IDs come from the new batch's ID (§5.2), so the original items are never modified. The response maps each original item to its retry item.

#### 11.3.2 Client webhooks
- **Tables:**
  - `webhook_subscriptions` (`id`, `tenant_id`, `url`, `secret` encrypted at rest, `event_types[]`, `active`).
  - `webhook_deliveries` (`id`, `subscription_id`, `event_id`, `attempt`, `status_code`, `next_attempt_on_utc`), with `UNIQUE (subscription_id, event_id)`.
- **`WebhookDeliveryWorker`** consumes integration events and POSTs signed payloads with the headers `X-PayRail-Signature: t={unix},v1={HMAC-SHA256(secret, t + "." + body)}` and `X-PayRail-Event-Id`.
- Retries use exponential backoff for up to 24 hours, then the delivery is dead-lettered. Clients deduplicate using `X-PayRail-Event-Id`.
- **Events sent:** `batch.approved`, `batch.completed`, `batch.partially_failed`, `batch.failed`, `payout.succeeded`, `payout.failed`.
- **SSRF protection:** reject subscription URLs that resolve to private, loopback, or link-local addresses, and require HTTPS outside development.

### 11.4 Tier C: Money & compliance

#### 11.4.1 Fees and charges
- **`FeeSchedule`** (domain): tiered by provider and channel. Each tier has `MinAmount`, `MaxAmount`, a flat fee and/or a percentage, and a currency. Computing a fee returns `Money`, rounded per §3.1.
- Each item stores `fee_amount` at validation time. The reservation is `amount + fee`.
- **New `LedgerEntryType` values:**
  - `FeeCharge`: on settlement.
  - `FeeReversal`: on compensation, if the provider refunds the fee.
- The §3.5 reconciliation invariant must include fees.
- **Excise duty or tax on fees** is configured as a separate fee component so it can be reported on its own.

#### 11.4.2 Limits & velocity controls
- **`LimitPolicy`**, configured per account and per tenant:
  - maximum per transaction,
  - maximum per recipient per day,
  - maximum account outflow per day,
  - maximum batch total.
- Provider caps, such as M-Pesa B2C per-transaction and daily limits, are enforced by each adapter's validator.
- **Checked during `Validating`.** A breach either marks the row `Failed` (`LIMIT_EXCEEDED`) or blocks approval of the whole batch, depending on the limit type.
- Daily outflow totals live in `account_daily_outflow` (`account_id`, `date`, `amount`), updated in the same transaction as the reservation. This keeps the check race-free and avoids Redis.

#### 11.4.3 Sanctions & watchlist screening
- **Port:** `ISanctionsScreener.ScreenAsync(name, identifier)`, which returns `Clear`, `PotentialMatch(score, list)`, or `Match`.
- Screening runs during `Validating`:
  - `Match` items are marked `Failed` (`SANCTIONS_HIT`).
  - `PotentialMatch` items go to `OnHold` (a new `PayoutStatus`) until a compliance user calls `ClearHold()` or `MarkFailed(...)`.
- **New transitions:** `Pending` → `OnHold` → `Pending` | `Failed`.
- **Table:** `screening_results` (`payout_item_id`, `result`, `list_name`, `score`, `screened_on_utc`, `reviewed_by`, `reviewed_on_utc`).

#### 11.4.4 Account top-ups
- **`FundingAccount.CreditFunds(Money amount, string externalReference)`** increases `AvailableBalance` and appends a `TopUpCredit` ledger entry.
- **Sources:**
  - M-Pesa C2B confirmation callbacks.
  - Bank deposit notifications.
  - Manual credit by an admin, which requires maker-checker.
- Each source is deduplicated through `inbox_messages`, keyed by the provider transaction ID.
- **Endpoint:** `POST /api/v1/webhooks/providers/{providerCode}/deposits`, with HMAC verification (§7.2).

#### 11.4.5 Statements & reconciliation reports
- `GET /api/v1/accounts/{id}/statement?from=&to=&format=csv|pdf` streams ledger entries with opening and closing balances. It is built only from `ledger_entries`, never from current balances.
- **`ProviderReconciliationJob`** (daily) imports each provider's settlement file through `IProviderSettlementSource` and matches its lines against `payout_items.provider_reference`.
- It reports three kinds of mismatch: paid but not recorded, recorded but not paid, and amount mismatch. They go to `reconciliation_exceptions` for manual review.
- **The job never adjusts balances automatically.**

### 11.5 Tier D: Operations

#### 11.5.1 Scheduled & recurring batches
- **Table:** `batch_schedules` (`id`, `template_batch_id` or `recipient_list_id`, `cron`, `time_zone` IANA, e.g., `Africa/Nairobi`, `next_run_on_utc`, `active`).
- **`BatchSchedulerWorker`** claims due schedules with `FOR UPDATE SKIP LOCKED`.
- Each run creates a batch whose ID is `DeterministicId("{scheduleId}:run:{scheduledForUtc:O}")`, so a crashed scheduler can't create the same run twice.
- **Scheduled batches still need approval,** unless the schedule itself was approved with a fixed maximum total and the run stays under it.

#### 11.5.2 Pause, resume, cancel
- **New `BatchStatus`:** `Paused`.
  - `Processing` → `Paused` → `Processing`.
  - `Processing` or `Paused` → `Cancelled` (terminal).
- **`PayoutDisbursementConsumer` checks the batch status before `MarkProcessing()`.** If the batch is `Paused`, it leaves the item `Pending` and lets the message be redelivered after a delay. If the batch is `Cancelled`, it marks the item `Failed` (`BATCH_CANCELLED`) and stages `PayoutItemFailedEvent`, which releases the item's funds.
- **Items already `Processing` are never cancelled** (§1.5).

#### 11.5.3 Provider routing & failover
- **`IProviderRouter.Select(recipient, amount, currency)`** chooses an adapter from routing rules: recipient type, amount band, provider health, and cost.
- When an adapter's circuit breaker is open, new items go to the next eligible provider.
- **Failover never re-routes an item already `Processing` or `Unknown`.** Doing so could pay the item twice.
- Store `provider_code` on `payout_items` when the item is dispatched.

#### 11.5.4 Recipient address book
- **Table:** `recipients` (`id`, `tenant_id`, `display_name`, `identifier`, `channel`, `verified_name`, `verified_on_utc`, `created_by`), with `UNIQUE (tenant_id, channel, identifier)`.
- **Recipient lists:** `recipient_lists` and `recipient_list_members` (`list_id`, `recipient_id`, `default_amount`).
- `POST /api/v1/payout-batches/from-list` builds a batch from a list. It goes through the same validation and approval as a CSV upload.
- The identifier is masked in responses unless the caller has the `recipients:read-pii` permission.

#### 11.5.5 Operations dashboard
- Read-only query endpoints under `/api/v1/ops/` for:
  - batch progress (counts by status),
  - items stuck in `Processing` beyond the threshold,
  - dead-lettered outbox messages and webhook deliveries,
  - success rate and p95 latency per provider,
  - circuit breaker states.
- **Export the same figures as OpenTelemetry metrics**, e.g., `payrail.payouts.processed{provider,status}`, `payrail.outbox.lag_seconds`, `payrail.items.stuck_processing`.
- Admin actions are separate idempotent endpoints, each written to the audit log (§11.6.2): replay a dead letter, force reconciliation of an item.

### 11.6 Tier E: Platform

#### 11.6.1 Multi-tenancy
- Every aggregate and table gains `tenant_id` (non-null and indexed). It is the leading column of every composite unique index except those keyed by globally unique IDs.
- **`ITenantContext`** is resolved from the API key or JWT. EF Core global query filters scope every query.
- **Defense in depth:** PostgreSQL row-level security on `tenant_id`, using `SET app.tenant_id`, so a missed filter cannot leak data between tenants.
- `DeterministicId` keys include `tenantId` wherever the input could collide across tenants.
- **Integration test:** tenant A's credentials cannot read, approve, or retry tenant B's batches. The API must return `404`, not `403`, so it doesn't reveal that the resource exists.

#### 11.6.2 Roles, permissions & audit trail
- **Roles:**
  - `Uploader`: create batches and run previews.
  - `Approver`: approve or reject.
  - `Compliance`: review screening holds.
  - `Viewer`: read only.
  - `Admin`: users, limits, schedules, webhooks.
- Permissions are checked in handlers through `IAuthorizationService`, not only by endpoint attributes.
- **Table:** `audit_log` (`id`, `tenant_id`, `actor_id`, `action`, `target_type`, `target_id`, `before` jsonb, `after` jsonb, `ip`, `occurred_on_utc`). It is append-only like `ledger_entries` (§3.5) and written in the same transaction as the action it records.

#### 11.6.3 Recipient SMS notifications
- **`RecipientNotificationConsumer`** handles `PayoutItemSucceededEvent` and sends an SMS through `ISmsSender` (e.g., Africa's Talking): "You have received KES 5,000.00 from {SenderDisplayName}. Ref {ProviderReference}."
- Notifications are opt-in per batch. The template is configured per tenant and rendered with `Money` formatting.
- Deduplicated through `inbox_messages`. **A failed SMS never affects payout state.**

#### 11.6.4 Excel uploads
- Accept `.xlsx` with a streaming reader (e.g., `ExcelDataReader` or the `DocumentFormat.OpenXml` SAX reader), never a whole-workbook DOM load.
- It implements the same `IBulkPayoutStreamReader`, picked by content type and magic bytes, never by file extension alone.
- Only the first sheet is read. Formulas are read as their cached values. Macros (`.xlsm`) are rejected.
- `GET /api/v1/payout-batches/template?format=csv|xlsx` returns the canonical template.

### 11.7 Phase 2 test gates (in addition to §9)
- **Maker-checker:**
  - The uploader cannot approve their own batch.
  - Two concurrent approvals of the same batch produce one `Approved` transition and one ingestion.
- **Dry run:** after a preview, the row counts in every table are unchanged.
- **Pause/cancel:** cancelling partway through processing releases funds only for `Pending` items, and the §3.5 invariant holds.
- **Failover:** an open circuit breaker never causes an item in `Processing` to be dispatched to a second provider.
- **Multi-tenancy:** the cross-tenant access test above, run against every endpoint.
- **Webhooks:** duplicate event delivery produces one `webhook_deliveries` row per subscription, and SSRF URLs are rejected.

### 11.8 Phase 2 open decisions (defaults until confirmed)
| Decision | Default |
| :--- | :--- |
| Dual-approval threshold | KES 1,000,000 equivalent. |
| Name-match threshold | Jaro-Winkler ≥ 0.85. Below that, show a warning, do not block. |
| Duplicate detection window | 7 days. |
| Who pays fees (sender vs. recipient) | Sender: the fee is added on top of the amount. |
| Sanctions provider | Port only, with a stub screener in v1. Provider to be chosen. |
| SMS provider | Africa's Talking behind `ISmsSender`. |
| Single- vs. multi-tenant at launch | **Decided (2026-12-15): multi-tenant from v1.** `tenant_id` on every table, query filters + RLS (§11.6.1). |
| Sign-in for people (§11.6.2) | Local accounts (PBKDF2-SHA256) with PayRail-issued 1-hour JWTs, no refresh tokens. An external OIDC provider can replace sign-in later. |
| Roles an API key may hold | Uploader, Viewer, Compliance. Never Approver or Admin, so approvals and user management always need a person. |
| Email uniqueness | Unique across tenants (sign-in finds the person before the tenant is known). |
