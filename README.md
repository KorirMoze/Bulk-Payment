# PayRail.BulkPayoutEngine

Crash-safe, multi-tenant bulk disbursement engine with an append-only ledger (.NET 11, PostgreSQL, Redis,
RabbitMQ / Azure Service Bus). The specification is [AGENTS.md](AGENTS.md); the design is documented in
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Prerequisites

* .NET SDK 11.0.101+ (pinned in `global.json`)
* Docker (integration tests use Testcontainers; local run uses `docker-compose.yml`)
* A Redis instance. By default the local setup reuses the one already on `localhost:6379`. Start the bundled one with
  `docker compose --profile redis up -d` if you don't have one.

## Verify (AGENTS.md §9)

```bash
dotnet restore
dotnet build --configuration Release --no-restore
dotnet test --configuration Release --no-build
```

## Run locally

```bash
docker compose up -d                       # Postgres 17 (+ payrail_app role), RabbitMQ 4, Seq
# Existing Redis with a password? Keep it out of source control:
dotnet user-secrets set "ConnectionStrings:Redis" "localhost:6379,password=<your-redis-password>" --project src/PayRail.Api
dotnet run --project src/PayRail.Api       # http://localhost:5080, migrates + seeds a dev account
```

Development config seeds tenant `11111111-…` (API key `dev-tenant-key`) with account
`22222222-2222-2222-2222-222222222222` holding KES 5,000,000.

Swagger UI is at <http://localhost:5080/swagger> (OpenAPI document: `/openapi/v1.json`). Click **Authorize** and enter
`dev-tenant-key`. Batch creation also asks for an `Idempotency-Key`: use any new value per batch, and reuse it to see
the replay.

```bash
curl -H "X-Api-Key: dev-tenant-key" -H "Idempotency-Key: $(uuidgen)" \
     -F sourceAccountId=22222222-2222-2222-2222-222222222222 -F currency=KES \
     -F file=@docs/samples/payroll-sample.csv \
     http://localhost:5080/api/v1/payout-batches/upload

curl -H "X-Api-Key: dev-tenant-key" http://localhost:5080/api/v1/payout-batches/{batchId}
curl -H "X-Api-Key: dev-tenant-key" "http://localhost:5080/api/v1/payout-batches/{batchId}/items?status=Failed"
curl -H "X-Api-Key: dev-tenant-key" http://localhost:5080/api/v1/accounts/22222222-2222-2222-2222-222222222222
```

The default provider is `chaos-mock`, a fake rail with weighted settled, accepted, rejected and unknown outcomes. Seq
(traces, metrics, logs over OTLP) is at http://localhost:5341.
