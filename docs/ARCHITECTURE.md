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
| 2026-12-15 | **Controllers instead of Minimal APIs** at the HTTP edge. | Team preference. AGENTS.md §7.1 updated. Same routes, DTOs, guards and ProblemDetails. |
| 2026-12-15 | **Separate `PayRail.Worker` process** for all background work. | The API is web-only. Each can be scaled and deployed on its own. |
| 2026-12-19 | **Nuxt web app** in `web/`, talking to the API through its own server. | The tenant API key stays on the Nuxt server and never reaches the browser. |
| 2026-12-23 | **Users, roles and audit log (§11.6.2) before maker-checker.** | Maker-checker needs to know who uploaded and who approves; an API key only identified a tenant. |
| 2026-12-23 | **Local accounts with PayRail-issued JWTs** (`TODO(decision)`). | PBKDF2-SHA256 passwords, 1 h tokens, no refresh yet. An external OIDC provider (Entra ID, Auth0, Keycloak) can replace sign-in later without touching handlers. |
| 2026-12-23 | **API keys act as service accounts** with roles. | Keys an admin issues live in `api_keys` (hash only); configured `Tenancy:ApiKeys` stay for bootstrap and tests. Keys may not hold Approver or Admin (`TODO(decision)`). |

## 2. Domain model

`PayRail.Domain` is grouped by kind, so every table-backed entity sits in one folder:

| Folder | Contains |
| :--- | :--- |
| `Entities/` | `FundingAccount`, `PayoutBatch`, `PayoutItem`, `LedgerEntry`, `BulkImportChunk`, `PayoutBatchStatusChange`, `User`, `ApiKey`, `AuditLogEntry` (each maps to one table) |
| `Enums/` | `BatchStatus`, `PayoutStatus`, `LedgerEntryType`, `UserRole` |
| `Extensions/` | `BatchStatusExtensions`, `PayoutStatusExtensions` (`IsTerminal()`) |
| `ValueObjects/` | `Money` |
| `Exceptions/` | `DomainException` |
| `Common/` | `ITenantOwned`, `CurrencyRegistry`, `DeterministicId`, `FailureCodes` |

Entities are only the class: properties, no behavior. Their constructors and setters are `internal`.

**State changes go through domain services** in `PayRail.Domain/Services/`. These are plain static classes, so they need
no DI. The diagram below shows each entity's operations; the code lives in these services:

| Service | Methods | Rules it guards |
| :--- | :--- | :--- |
| `FundingAccountService` | `ReserveFunds`, `SettleReservedFunds`, `ReleaseReservedFunds`, `CanReserve` | Positive amount, same currency, no balance below zero |
| `PayoutItemStateService` | `MarkProcessing`, `MarkSucceeded`, `MarkFailed`, `AttachProviderReference` | Allowed transitions; nothing leaves `Succeeded`/`Failed` |
| `PayoutBatchStateService` | `StartIngestion`, `CompleteIngestion`, `Finalize` | Allowed transitions; finalize only when every item is done |
| `UserStateService` | `AssignRoles`, `Deactivate`, `Reactivate`, `CanSignIn`, `RecordFailedSignIn`, `RecordSuccessfulSignIn`, `SetPasswordHash` | At least one role; five wrong passwords lock the account for 15 minutes; service accounts never sign in |
| `ApiKeyStateService` | `Revoke`, `IsActive` | A key is revoked once and never comes back |

```csharp
PayoutItemStateService.MarkFailed(item, e.FailureCode, e.FailureReason, now);
FundingAccountService.ReleaseReservedFunds(account, item.Amount);
```

**Creation goes through factories:**

| Interface (`Application/Abstractions/Factories/`) | Implementation (`Infrastructure/Factories/`) | Methods |
| :--- | :--- | :--- |
| `IFundingAccountFactory` | `FundingAccountFactory` | `Open` |
| `IPayoutBatchFactory` | `PayoutBatchFactory` | `Create` (status `Uploaded`) |
| `IPayoutItemFactory` | `PayoutItemFactory` | `CreatePending`, `CreateRejected` |
| `ILedgerEntryFactory` | `LedgerEntryFactory` | `Record` (copies the balances after the change) |
| `IBulkImportChunkFactory` | `BulkImportChunkFactory` | `Create` |
| `IPayoutBatchStatusChangeFactory` | `PayoutBatchStatusChangeFactory` | `Record` |
| `IUserFactory` | `UserFactory` | `CreatePerson` (normalized email), `CreateServiceAccount` |
| `IApiKeyFactory` | `ApiKeyFactory` | `Issue` (hash and prefix only) |
| `IAuditLogFactory` | `AuditLogFactory` | `Record` (before/after snapshots as JSON) |

The factories check the creation rules and compute the deterministic ids (§5.2). `PayRail.Domain` grants
`InternalsVisibleTo` only to `PayRail.Infrastructure` (and its own tests), so nothing else can build an entity and skip
those checks. Application code receives the interfaces by injection; `AddPayRailDataStores` registers them
(`AddPayRailEntityFactories`).

`OutboxMessage` and `InboxMessage` are tables too, but they are messaging plumbing, not business entities, so they
live in `PayRail.Infrastructure/Persistence/Outbox/`.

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
      decimal Amount
      string Currency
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
| `payout_batches` | `id` | `(tenant_id, source_account_id, created_on_utc)`; `(status, created_on_utc)`; `(tenant_id, created_on_utc, id)` for the batch list | `xmin` | yes |
| `payout_items` | `id` | `UNIQUE (tenant_id, batch_id, line_number)`; `UNIQUE (tenant_id, batch_id, external_reference) WHERE external_reference IS NOT NULL`; `(batch_id, status)`; `(status, updated_on_utc)` | `xmin` | yes |
| `bulk_import_chunks` | `id` | `UNIQUE (tenant_id, batch_id, chunk_index)` | none | yes |
| `ledger_entries` | `id` | append-only trigger (UPDATE/DELETE/TRUNCATE rejected); `(tenant_id, account_id, occurred_on_utc)`; `(payout_item_id)` | none | yes |
| `payout_batch_status_changes` | `id` (UUIDv7) | append-only trigger; `(tenant_id, batch_id, occurred_on_utc)`; FK `batch_id` | none (committed with its transition) | yes |
| `users` | `id` (UUIDv7) | `UNIQUE (email) WHERE email IS NOT NULL` (across tenants: sign-in finds the person before the tenant is known); `(tenant_id, display_name)`; `roles text[]` | `xmin` | yes |
| `api_keys` | `id` (UUIDv7) | `UNIQUE (key_sha256)`; `(tenant_id, created_on_utc)`; FK `user_id` → `users` (the service account) | `xmin` | yes |
| `audit_log` | `id` (UUIDv7) | append-only trigger; `(tenant_id, occurred_on_utc)`; `(tenant_id, target_type, target_id)`; `before`/`after` `jsonb` | none (committed with its action) | yes |
| `outbox_messages` | `id` (= `EventId`) | partial `(occurred_on_utc) WHERE processed_on_utc IS NULL`; `tenant_id` column | `FOR UPDATE SKIP LOCKED` | no (system) |
| `inbox_messages` | `(message_id, consumer_name)` | `tenant_id` column | none | no (system) |

### Multi-tenancy (defense in depth)

1. **`ITenantContext`** (scoped). Set from the caller's credentials at the edge (bearer token or API key, §8), from `TenantId` on consumed events, or
   switched to *system scope* by trusted background workers (outbox dispatcher, finalizer, reconciliation).
2. **EF Core global query filters** on every tenant-owned entity: `IsSystem || TenantId == current`.
3. **PostgreSQL RLS** (`ENABLE` + `FORCE`) on every tenant-owned table:
   `current_setting('app.tenant_id', true) IN ('*', tenant_id::text)`, for both `USING` and `WITH CHECK`.
   `TenantSessionInterceptor` runs `set_config('app.tenant_id', …)` on every connection open; `'*'` is system
   scope, and an unset value matches nothing.
4. **The app must connect as a non-superuser role** (`payrail_app`, `NOSUPERUSER NOBYPASSRLS`). Superusers bypass
   RLS. Grants are not part of the migrations: `deploy/postgres/init/01-app-role.sql` creates the role and sets
   `ALTER DEFAULT PRIVILEGES … GRANT SELECT, INSERT, UPDATE ON TABLES TO payrail_app`, so every table the owner
   creates is reachable without `DELETE`/`TRUNCATE`. `ledger_entries`, `payout_batch_status_changes` and `audit_log`
   are kept append-only by their triggers, which apply to every role, including the owner.
5. Unique indexes lead with `tenant_id`, except those keyed by globally unique ids (primary keys, inbox).

### Schema guards declared in the EF Core model

RLS and the append-only trigger are model metadata. No raw SQL is written in migrations:

```csharp
builder.HasTenantRowLevelSecurity();                  // every tenant-owned entity
builder.HasTenantRowLevelSecurity().IsAppendOnly();   // LedgerEntry
```

* `Persistence/Schema/PayRailAnnotations.cs` defines the `PayRail:RowLevelSecurity` and `PayRail:AppendOnly`
  entity annotations.
* `PayRailAnnotationProvider` (extends `NpgsqlAnnotationProvider`) moves them onto the table, so `dotnet ef
  migrations add` writes them into the migration (`.Annotation("PayRail:AppendOnly", true)`) and the snapshot.
  Adding or removing a guard shows up as a normal model diff.
* `PayRailMigrationsSqlGenerator` (extends `NpgsqlMigrationsSqlGenerator`) turns those annotations into DDL on
  `CreateTable`, `AlterTable` and `DropTable`:
  * `ENABLE` and `FORCE ROW LEVEL SECURITY`, plus the `tenant_isolation` policy;
  * the `{table}_reject_mutation()` function and its `BEFORE UPDATE OR DELETE` and `BEFORE TRUNCATE` triggers.
* Both services are registered with `ReplaceService` in `PersistenceSetup.Configure`, so runtime migration,
  `dotnet ef database update` and `dotnet ef migrations script` all emit the same SQL. The schema is a single
  `InitialCreate` migration.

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
* **Batch status history.** Creating a batch and each transition (`Uploaded → Ingesting → Processing → terminal`)
  append one `payout_batch_status_changes` row, with a short reason such as `"95 items, 86 reserved, total KES
  860.00"` or `"38 succeeded, 2 failed"`. The row is saved in the same transaction as the status change, so a
  transition that loses an `xmin` race rolls its row back too. Crash reruns and racing workers leave exactly one row
  per transition. The idea comes from Mojaloop's `bulkTransferStateChange`. Here it is written explicitly next to
  each `PayoutBatchStateService` call rather than by an interceptor, so the write is visible in the handler.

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

## 8. HTTP edge (§7)

### Endpoints (`/api/v1`, thin `[ApiController]` controllers → explicit handlers)

Controllers live in `PayRail.Api/Controllers/`:

* `PayoutBatchesController`
* `AccountsController`
* `OpsController`
* `ProviderWebhooksController`
* `AuthController` (sign-in, `me`), `UsersController`, `ApiKeysController`

Each takes its handlers by constructor injection. Each action does three things: map the request DTO, call the handler, map the response.

### Users, roles and sign-in (§11.6.2)

**Who is calling** is decided in one place, `TenantResolutionMiddleware`, which sets `ITenantContext` and
`ICurrentUser` for the request:

| Request | Credential | Scope |
| :--- | :--- | :--- |
| `POST /api/v1/webhooks/...` | HMAC signature | system, no user |
| `POST /api/v1/auth/login` | email + password in the body | system, no user. `SignInHandler` refuses any other scope. |
| `X-Api-Key` header | a configured key (`Tenancy:ApiKeys`, default roles Uploader + Viewer) or one issued through `/api-keys` | the key's tenant; its service account's roles |
| `Authorization: Bearer` | JWT (HS256) validated by `UseAuthentication` | the token's tenant; **current** roles loaded from `users` |

The token carries only `sub` (user) and `tid` (tenant). `IPrincipalLookup` reloads the user's roles and
active flag on each request, cached for 30 s, so a role change or deactivation applies within 30 s on every API
instance, and at once on the instance that made it. Revoked keys work the same way.

**What they may do** is checked in handlers, not only on endpoints: each handler calls
`IPermissionChecker.Demand(Permission.X)` first. Roles map to permissions in one table, `RolePermissions`:

| Role | Permissions |
| :--- | :--- |
| Uploader | ViewPayouts, CreateBatches |
| Approver | ViewPayouts, ApproveBatches |
| Compliance | ViewPayouts, ReviewScreening |
| Viewer | ViewPayouts |
| Admin | ViewPayouts, ManageUsers, ManageApiKeys (not CreateBatches or ApproveBatches, so an admin alone cannot bypass maker-checker) |

**Sign-in rules:** emails are unique across tenants and stored lower-case. Every failure returns the same message, and
an unknown email still costs one hash check, so responses don't reveal which accounts exist. Five wrong passwords
lock the account for 15 minutes. Sign-in is also limited to 10 attempts per minute per client IP. The API trusts
`X-Forwarded-For` only from loopback proxies by default (the Nuxt server), so the limit and the audit log see the
person and not the web server. Passwords are PBKDF2-SHA256 with 600,000 iterations. Older, weaker hashes still verify
and are replaced at the next sign-in.

**Secrets:** `Auth:Jwt:SigningKey` (32+ bytes) comes from user-secrets or a vault. Without it, Development and
Testing use a random key per process, and other environments refuse to start.

**Audit log:** admin actions (`user.created`, `user.roles_changed`, `user.deactivated`, `user.reactivated`,
`api_key.created`, `api_key.revoked`), password changes, sign-ins, failed sign-ins and lockouts are written to
`audit_log` through `IAuditTrail`, in the same transaction as the change. Snapshots hold names and roles, never
passwords or keys.

| Method & path | Auth | Idempotency | Handler | Success |
| :--- | :--- | :--- | :--- | :--- |
| `POST /payout-batches` (JSON rows, ≤ 10,000) | token or key | required | `CreatePayoutBatchHandler` | `202` + `Location` |
| `POST /payout-batches/upload` (multipart CSV, ≤ 200 MB) | token or key | required | `CreatePayoutBatchHandler` | `202` + `Location` |
| `GET /payout-batches?sourceAccountId=&status=&pageToken=&take=` | token or key | – | `ListPayoutBatchesHandler` | newest first, opaque page token (≤ 100 per page), item counts + ingestion progress |
| `GET /payout-batches/template` | token or key | – | – | CSV: canonical header + one example row |
| `GET /payout-batches/{id}` | token or key | – | `GetPayoutBatchHandler` | batch, item counts and amounts by status, chunks and rows imported |
| `GET /payout-batches/{id}/items?status=&afterLine=&take=` | token or key | – | `ListPayoutItemsHandler` | keyset page, masked recipients |
| `GET /payout-batches/{id}/items/export?status=` | token or key | – | `ExportPayoutItemsHandler` | streamed CSV, masked recipients, formula-safe cells |
| `GET /payout-batches/{id}/status-history` | token or key | – | `GetPayoutBatchStatusHistoryHandler` | status timeline, oldest first |
| `GET /payout-batches/{id}/ledger-summary` | token or key | – | `GetPayoutBatchLedgerSummaryHandler` | holds / settlements / compensations; `reserved == inFlight` check |
| `GET /accounts` | token or key | – | `ListFundingAccountsHandler` | the tenant's accounts and balances |
| `GET /accounts/{id}` | token or key | – | `GetFundingAccountHandler` | balances |
| `GET /ops/summary?from=&to=` | token or key | – | `GetOpsSummaryHandler` | per currency: paid out and released (ledger), failed (items) in the period; processing and balances now |
| `POST /auth/login` | none (rate-limited, 10/min per IP) | – | `SignInHandler` | `200 {accessToken, expiresOnUtc, user}` |
| `GET /me` | token or key | – | `GetCurrentUserHandler` | tenant, user, roles, permissions |
| `POST /me/password` | token | – | `ChangePasswordHandler` | `200` user |
| `GET /users`, `POST /users`, `PUT /users/{id}/roles`, `POST /users/{id}/deactivate`, `POST /users/{id}/reactivate` | token or key, ManageUsers | – | `ListUsersHandler`, `CreateUserHandler`, `UpdateUserRolesHandler`, `SetUserActiveHandler` | audited |
| `GET /api-keys`, `POST /api-keys`, `POST /api-keys/{id}/revoke` | token or key, ManageApiKeys | – | `ListApiKeysHandler`, `CreateApiKeyHandler`, `RevokeApiKeyHandler` | the key is in the `201` body only; audited |
| `POST /webhooks/providers/{providerCode}` | HMAC signature | inbox (provider event id) | `ProviderWebhookHandler` | `200 {outcome}` |
| `GET /health/live`, `GET /health/ready` | – | – | health checks (PostgreSQL) | `200` |
| `GET /openapi/v1.json`, `GET /swagger` | – | – | OpenAPI document + Swagger UI | Development, or `OpenApi:Enabled=true` |

### API documentation

`Microsoft.AspNetCore.OpenApi` generates the document. Swagger UI (`Swashbuckle.AspNetCore.SwaggerUI`) only renders
it. Two transformers in `PayRail.Api/OpenApi/` describe what the edge middleware enforces but endpoint metadata
cannot express:

* **`ApiKeySecurityTransformer`:**
  * declares the `Bearer` (JWT) and `ApiKey` (`X-Api-Key`) schemes, which Swagger UI exposes as **Authorize**;
  * accepts either on every tenant endpoint, but adds neither to sign-in or to provider webhooks, which use HMAC.
* **`EdgeHeadersOperationTransformer`** adds header parameters:
  * `Idempotency-Key` (required) on `[RequireIdempotencyKey]` actions;
  * `X-Signature` on `[RequireWebhookSignature]` actions;
  * optional `X-Correlation-Id` everywhere.

  Header names come from the same options the middleware reads.

**Response codes come from API conventions, not per-action attributes.** Every controller carries
`[ApiConventionType(typeof(PayRailApiConventions))]` (`PayRail.Api/OpenApi/`). An action picks up the convention
whose name is a prefix of its own (`GetLedgerSummary` → `Get`), and then the one whose parameters fit: an `…Id`
parameter adds `404`, a `request` parameter adds `400`. Every tenant action documents `401`. Errors are documented as
`application/problem+json`; the success body type comes from the action's return type (named explicitly for the `202`
on batch creation, which ASP.NET Core does not infer). Name a new action after the convention it should follow
(`Get…`, `List…`, `Create…`, `Upload…`, `Export…`, `Template…`, `Handle…`), or add a convention. Any
`[ProducesResponseType]` or `[Produces]` on an action or controller switches the conventions off for it. Only the
documentation comes from here; the codes themselves come from the exception handler and middleware.
`OpenApiTests.Every_operation_documents_its_status_codes_and_success_body` pins the codes for every operation.

The docs are not exposed outside Development unless `OpenApi:Enabled` is set (covered by `OpenApiTests`).

Both create endpoints render to the same canonical CSV and ingestion path. The batch id is
`DeterministicId("{tenantId}:batch:{Idempotency-Key}")`, so even if Redis loses its state a retry maps onto the same
batch (`DuplicateKeyException` → the existing batch is returned). Every attempt writes its own storage key, so a losing
concurrent attempt can never overwrite the winner's file. Headers are validated on upload (`400` for an unreadable
header).

### HTTP contract boundary (DTOs)

The public API has its own types in `PayRail.Api/Contracts/{PayoutBatches,Accounts,Webhooks}/`:

| Kind | Examples |
| :--- | :--- |
| Requests | `CreatePayoutBatchRequest`, `UploadPayoutBatchRequest` (form), `ListPayoutItemsRequest` (query), `ProviderWebhookRequest` |
| Responses | `PayoutBatchAcceptedResponse`, `PayoutBatchResponse`, `PayoutItemPageResponse`, `FundingAccountResponse`, `ProviderWebhookResponse` |
| Mappings | Hand-written `ToCommand` / `ToQuery` / `ToResponse` extensions next to the DTOs. No AutoMapper (§8). |

```text
HTTP JSON ⇄ Controller ⇄ Request/Response DTO ⇄ (mapping) ⇄ Command/Query/ReadModel ⇄ Handler ⇄ Domain
            └────────────── PayRail.Api ──────────────┘             └──────── PayRail.Application ────────┘
```

Rules:

* Application read models (`PayoutBatchView`, `Page<T>`, …) and Domain types (`BatchStatus`, `PayoutStatus`, `Money`)
  never cross the HTTP boundary.
* Statuses go over the wire as strings. An unknown `status` filter is a `400` with a field error, not a binding failure.
* Internal refactors cannot silently change the public JSON. `ApiContractBoundaryTests` fails the build if a contract
  DTO exposes a Domain, Application or Infrastructure type.

### Composition root

`Program.cs` only composes:

1. `AddPayRailObservability("payrail-api")`
2. `AddPayRailRequestHandlers()`
3. `AddPayRailDataStores(config)`
4. `AddPayRailApi(config)`

Then it calls `PrepareDatabaseAsync()`, `UsePayRailPipeline()` and `MapPayRailEndpoints()` (docs, health checks,
`MapControllers()`). The API-only registrations live in `PayRail.Api/Hosting/`: HTTP and ProblemDetails, OpenAPI,
the idempotency edge, health checks, request logging and ASP.NET Core telemetry. See §10 for the worker.

### Pipeline order

`UseForwardedHeaders` (client IP from a trusted proxy) → `UseExceptionHandler` → `CorrelationIdMiddleware` (reads
`X-Correlation-Id` or generates a v7 GUID, echoes it, log scope, trace tag) → `UseAuthentication` (validates a bearer
token) → `TenantResolutionMiddleware` (token or `X-Api-Key` → `ITenantContext` + `ICurrentUser`; webhooks and sign-in
get system scope) → routing → rate limiter (sign-in) → `WebhookSignatureMiddleware` → `IdempotencyMiddleware` →
endpoint.

### ProblemDetails (RFC 9457)

| Status | Cause |
| :--- | :--- |
| 400 | `RequestValidationException` (field errors), `InvalidPayoutFileException`, missing `Idempotency-Key` |
| 401 | missing, unknown or expired credentials; failed sign-in (`AuthenticationFailedException`); invalid webhook signature |
| 403 | `ForbiddenException`: the caller's roles don't allow it (only for resources in their own tenant) |
| 404 | `NotFoundException`: missing aggregate **or another tenant's aggregate** (never 403) |
| 409 | `ConcurrencyConflictException`; `ConflictException` (email in use); idempotency key in progress |
| 429 | too many sign-in attempts from one IP |
| 422 | `DomainException`; idempotency key reused with a different payload |
| 503 | idempotency store unavailable (fail closed) |

Every problem carries `correlationId` and `instance`.

### `IdempotentShield.AspNetCore` (in-repo)

* **Idempotency** (actions marked `[RequireIdempotencyKey]`; Minimal API endpoints can use `.RequireIdempotencyKey()`). Redis is only touched for these endpoints. Fingerprint = SHA-256 over method, path and body
  (the body is buffered so the handler can read it). The Redis key is `{prefix}:{tenant}:{path}:{key}`. One Lua script
  atomically takes the `IN_PROGRESS` lock (with a fencing token) or returns the existing record:
  * in progress → `409`
  * completed → replay the stored status, body and `Location`, plus `Idempotent-Replayed: true`
  * different fingerprint → `422`

  A non-5xx response is stored for 24 h, but only if the token still owns the lock. A 5xx or an exception releases the lock.
* **Webhooks** (`[RequireWebhookSignature]`): `X-Signature: t={unix},v1={hex HMAC-SHA256(secret, t + "." + body)}`,
  fixed-time comparison, any configured secret per provider (rotation), at most 5 minutes of skew. Any failure → `401`
  with no hint about which check failed.

### Webhook handling (§4.3)

The endpoint runs in system scope. It loads the item to learn its tenant and correlation id, then in **one transaction**
inserts an inbox row (`DeterministicId("webhook:{provider}:{eventId}")`, consumer `ProviderWebhook:{provider}`) and
stages the succeeded or failed event. No domain methods run there. A duplicate inbox row or an already-staged
outcome → `200 {"outcome":"Duplicate"}`. An unknown payout → `404` and nothing is committed, so the provider can retry.
`TODO(decision)`: the canonical payload `{eventId, reference, status, providerReference, errorCode, errorMessage}`
stands in until provider schemas are confirmed.

### Observability

OpenTelemetry tracing (ASP.NET Core, HttpClient, `PayRail.BulkPayoutEngine` source with consumer spans linked via
`traceparent`) and metrics (`payrail.outbox.*`, `payrail.messages.consumed`, `payrail.payouts.reconciled`,
`payrail.items.stuck_processing`, runtime). OTLP export is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. Logs carry
`CorrelationId`/`TenantId`/`EventId` scopes. Recipients are masked, and secrets and API tokens are never logged. EF Core's own
error logs for expected duplicate-key and `xmin` conflicts are demoted to Debug because the unit of work handles them.

#### Logging (Serilog)

`PayRail.Infrastructure/Observability/ObservabilitySetup.cs` sets up logging, tracing and metrics the same way for both processes. They appear as `payrail-api` and `payrail-worker` (namespace `payrail`). Request logging is API-only (`PayRail.Api/Hosting/RequestLoggingExtensions.cs`).

* **Levels:** the `Serilog` section in appsettings (`MinimumLevel.Default` plus overrides such as
  `Microsoft.AspNetCore`, `Microsoft.EntityFrameworkCore` and `Polly`). Sinks are wired in code.
* **Console:** readable in Development (`[HH:mm:ss LVL] Source (correlationId): message`), compact JSON
  everywhere else, for container log collectors.
* **OTLP:** logs are exported when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (Seq in compose:
  `http/protobuf` → `{endpoint}/v1/logs`, or `grpc`). They share `service.name` with traces and metrics and carry
  trace/span ids, so a log line links to its trace.
* **Request logging:** one event per request (`HTTP POST /api/v1/payout-batches responded 202 in 12 ms`) with
  `CorrelationId`, `TenantId` and `Endpoint`. Levels:

  | Request | Level |
  | :--- | :--- |
  | `/health` | Verbose |
  | 4xx | Warning |
  | 5xx or an exception | Error |
  | everything else | Information |

  It records only method, path and status. Headers (API keys, signatures), query strings and bodies are never logged.
* **Scopes:** `ILogger.BeginScope` scopes become event properties:
  * HTTP requests: `CorrelationId`, `TenantId`;
  * consumers: `CorrelationId`, `EventId`, `TenantId`, `Consumer`;
  * ingestion: `BatchId`, `TenantId`, `CorrelationId`.

  This correlates the workers' logs without any Serilog-specific code in Application or Infrastructure. Those layers
  still depend only on `ILogger<T>`.
* **Startup failures:** these are logged as Fatal by a plain console logger in each `Program.cs`. For example, a
  missing or empty `ConnectionStrings:PayRail` stops the process straight away instead of retrying in a loop. Each host
  uses its own logger (`preserveStaticLogger`), so parallel test hosts never share a static one.

## 9. Local runtime & operations

* `docker-compose.yml`: Postgres 17 (init script creates `payrail_app NOSUPERUSER NOBYPASSRLS` with default
  privileges), RabbitMQ 4 (management UI on 15672), Seq as the OTLP sink. **Redis is not started by default**:
  the local setup reuses an existing Redis on `localhost:6379`. The bundled one is behind `--profile redis`. `--profile app`
  adds the `api` and `worker` containers (one Dockerfile, `--target api|worker`), which share the `payout-files` volume.
  The API container reads `PAYRAIL_REDIS`; the worker doesn't use Redis.
* Credentials that must not be committed (for example an existing Redis password) go in user-secrets or environment
  variables.
* Migrations need an owner connection (`ConnectionStrings:PayRailAdmin`). `Database:MigrateOnStartup` is for
  development only; production runs migrations as a separate privileged step (`dotnet ef migrations script
  --idempotent`, or `database update`). The app itself connects as `payrail_app`. In a non-compose environment, run
  the statements in `deploy/postgres/init/01-app-role.sql` before the first migration so default privileges apply.
* `DevSeed` (Development only) opens funding accounts, because top-ups are Phase 2 (§11.4.4).
* Smoke run (2026-12-15) against the real stack with `docs/samples/payroll-sample.csv` (1,200 rows):
  * every row ended terminal: 1,093 succeeded, 68 provider rejections, 27 Unknown outcomes resolved by reconciliation as not executed, 12 malformed rows
  * reserved balance returned to 0, and the ledger reconciles exactly
  * a retried upload with a new multipart boundary was replayed

### Multipart fingerprinting

Clients generate a new random multipart boundary on every retry. So `IdempotentShield` hashes multipart bodies part by
part (content-disposition, content type, content, all length-prefixed) rather than as raw bytes. Otherwise a genuine
retry would look like a different payload (`422`).

## 10. Processes: API and Worker

PayRail runs as two processes that share one database and one folder of uploaded files.

| | `PayRail.Api` | `PayRail.Worker` |
| :--- | :--- | :--- |
| Job | Accept batches and webhooks, answer queries | Move the money |
| Talks to | PostgreSQL, Redis (idempotency), file store | PostgreSQL, broker, payout provider, file store |
| Runs background work | Never | Always |
| Scales with | HTTP traffic | Batch volume and payout throughput |
| Image | `--target api` (aspnet runtime) | `--target worker` (plain .NET runtime) |

### How a batch crosses the two processes

```text
 API                                 database                        Worker
 ───                                 ────────                        ──────
 POST /upload ──► file + batch row ─► payout_batches (Uploaded) ──►  BatchIngestionWorker
                                                                        │ items, reservations,
                                     outbox_messages ◄──────────────────┘ outbox rows
                                           │
                                           └────────────────────────► OutboxDispatcher ──► broker
                                                                                             │
                                     payout_items ◄── settle / compensate ◄── saga consumers ◄┘
                                           ▲
                                           └──── PayoutReconciliationWorker (unclear outcomes)
 GET /payout-batches/{id} ◄───────── payout_batches ◄────────────── BatchFinalizerWorker
```

The processes never call each other. Everything passes through committed database rows, plus the broker inside the
worker. Either one can restart at any moment without losing work.

### What the worker runs (`PayRail.Worker/WorkerSetup.cs`)

```csharp
services
    .AddPayRailPayoutProcessing()                  // use cases: ingest, pay, reconcile, finalize
    .AddPayRailDataStores(configuration)           // PostgreSQL + uploaded files (shared with the API)
    .AddPayRailPaymentProviders(configuration)     // the payout rail
    .AddPayRailMessaging(configuration)            // outbox dispatcher + saga consumers
    .AddPayRailPollingWorkers(configuration);      // ingestion, reconciliation, finalizer
```

### Worker + WorkerService

Each polling job is a pair, the same shape as `OutboxDispatcherWorker` + `OutboxDispatcher`:

| | Folder | Answers | Contains |
| :--- | :--- | :--- | :--- |
| **Worker** | `PayRail.Worker/Workers/` | *When* does it run? | A `BackgroundService` built on `PollingWorker<TService>`: the on/off switch and the interval. No business logic. |
| **WorkerService** | `PayRail.Worker/Services/` | *What* does one run do? | Its own interface (`IBatchIngestionWorkerService : IWorkerService`, …) with `RunOnceAsync`. The Worker depends on the interface, never the class: find what is due across all tenants, then process each item in its own tenant scope, so one failure never blocks the rest. |
| **Use case** | `PayRail.Application/` | *What are the rules?* | Ingestion, finalization or reconciliation of one batch or item. |

`PollingWorker<TService>` holds the loop in one place:

* run once at startup, then every `PollInterval`;
* if a pass fails, log it and try again on the next tick, so a failure never stops the worker;
* if disabled in configuration, log that and do nothing.

`PollingWorkerTests` covers all three behaviors.

| Worker | WorkerService | Switch |
| :--- | :--- | :--- |
| `BatchIngestionWorker` | `BatchIngestionWorkerService` → `BatchIngestionService` | `Workers:Ingestion:Enabled` |
| `PayoutReconciliationWorker` | `PayoutReconciliationWorkerService` → `PayoutReconciliationService` | `Reconciliation:Enabled` |
| `BatchFinalizerWorker` | `BatchFinalizerWorkerService` → `BatchFinalizer` | `Workers:Finalizer:Enabled` |
| `OutboxDispatcherWorker` (Infrastructure) | `OutboxDispatcher` | `Outbox:Enabled` |
| RabbitMQ / Service Bus consumer host (Infrastructure) | push-based: one saga consumer per event | `Messaging:ConsumersEnabled` |

All jobs are safe to run as several copies at once:

* the outbox is claimed with `FOR UPDATE SKIP LOCKED`;
* consumers deduplicate through `inbox_messages`;
* chunk, item and event ids are deterministic;
* the finalizer and reconciliation are idempotent.

So `--scale worker=3` is safe. The switches let you split the work, for example one deployment with only consumers and
another with only ingestion.

### Source layout: one type per file

Interfaces and their implementations never share a file:

* each interface has its own file, named after it (`IPayoutItemRepository.cs`, `IOutbox.cs`, `IIdempotencyStore.cs`);
* each implementation has its own file next to the code that uses it (`PayoutItemRepository.cs`, `EfOutbox.cs`,
  `RedisIdempotencyStore.cs`);
* records and enums used by a port (`DisbursementResult`, `StuckPayoutItem`, `OutboundMessage`) also get their own files;
* ports live in `PayRail.Application/Abstractions/`. The one implementation that belongs in Application,
  `TenantContext`, lives in `PayRail.Application/Tenancy/`;
* Workers depend on per-service interfaces, registered as `AddSingleton<IBatchIngestionWorkerService, BatchIngestionWorkerService>()`.

Small groups that always change together still share a file: a command and its handler, an options class and its
section name, a set of related request/response DTOs.

### Shared configuration

* `ConnectionStrings:PayRail`: both processes, as `payrail_app`. Only the API has `PayRailAdmin`, for migrations in
  Development.
* `FileStorage:RootPath`: must point at the same folder in both. Relative paths resolve against each app's content
  root: locally both use `../../.data/storage` (repo `.data/storage`), and in containers the `payout-files` volume.
* User-secrets: both projects use the same `UserSecretsId`, so one `dotnet user-secrets set` serves both.

### Tests

* `EndToEndSagaTests` build their host with `AddPayRailWorker`, exactly what `PayRail.Worker` runs.
* `PayRailApiFactory` adds `AddPayRailWorker` to the test API host, so API tests can watch a batch get ingested and
  finalized. In production the two stay separate.

## 11. Web app (`web/`)

A Nuxt 4 app (Vue 3, Tailwind v4) with these screens, built from the Stitch designs:

| Page | Route | Reads |
| :--- | :--- | :--- |
| Sign in | `/login` | posts `/api/auth/login`. Every other page sends people here first (`app/middleware/auth.global.ts`). |
| Payouts overview | `/` | `ops/summary` (current month in EAT), `accounts`, `payout-batches?take=10`, plus the selected batch and its ledger summary |
| New batch | `/batches/new` | `accounts`, `payout-batches/template`; posts `payout-batches/upload` |
| Batch detail | `/batches/{id}` | the batch, `items`, `status-history`, `ledger-summary`, `items/export`. Polls every 4 s until the batch is terminal. |

### The browser never calls the API directly

```text
 browser ──► Nuxt server  /api/payrail/<path> ──► PayRail.Api  /api/v1/<path>
             (adds the person's bearer token from the encrypted session cookie)
```

`web/server/api/payrail/[...path].ts` is a small proxy (backend-for-frontend):

* **Allowlist.** It forwards only the GET routes the screens use, plus `POST payout-batches/upload`. Anything else is
  a `404`.
* **Headers.** It copies only `Accept`, `Content-Type`, `Content-Length`, `Idempotency-Key` and `X-Correlation-Id`.
  Browser cookies and other headers never reach the API.
* **Token.** It adds `Authorization: Bearer` from the signed-in session, plus `X-Forwarded-For` with the browser's
  IP. No session means `401` without calling the API. If the API answers `401` (user deactivated, token expired),
  the session is cleared so the app sends the person to sign in.
* **Uploads** are streamed, not buffered.

The upload page makes a new `Idempotency-Key` for each chosen file, so a double click or a retry replays the first
`202` instead of creating a second batch.

### Sign-in and the session

`web/server/api/auth/` signs people in against `POST /api/v1/auth/login`, then reads `GET /api/v1/me`. The access
token is kept in an encrypted, httpOnly, `SameSite=Lax` cookie (`payrail_session`, h3 `useSession`, key
`NUXT_SESSION_PASSWORD`), so page JavaScript never sees it. The browser only gets the person's name, roles and
permissions, which the UI uses to hide actions (for example **Upload CSV** for people without CreateBatches). The API
still checks every call. Tokens last an hour; after that the person signs in again (no refresh tokens yet).

### What the screens leave out for now

* Validate and Review & Approve steps: they need dry-run preview and maker-checker (§11.2).
* User and API key administration screens: the endpoints exist, but the proxy doesn't forward them yet (slice 4).
* Account names: accounts have no display name yet, so the UI shows currency and a short id.
* Channel: payout items don't record a channel yet.
* Rows that couldn't be read are stored with amount 0, so the UI shows "—" for their amount.
* The CSV export masks recipients, so it can't be fixed and uploaded again as it is.
