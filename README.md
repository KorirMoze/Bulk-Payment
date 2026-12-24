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
# Existing Postgres instead of the compose one? Create the role once (as postgres):
#   CREATE ROLE payrail_app LOGIN PASSWORD '<app-password>' NOSUPERUSER NOBYPASSRLS;
#   GRANT CONNECT ON DATABASE <db> TO payrail_app;  GRANT USAGE ON SCHEMA public TO payrail_app;
#   ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public GRANT SELECT, INSERT, UPDATE ON TABLES TO payrail_app;
# then point migrations (owner) and the app (payrail_app, never a superuser: it would bypass RLS) at it:
dotnet user-secrets set "ConnectionStrings:PayRailAdmin" "Host=localhost;Port=5432;Database=<db>;Username=postgres;Password=<pw>" --project src/PayRail.Api
dotnet user-secrets set "ConnectionStrings:PayRail" "Host=localhost;Port=5432;Database=<db>;Username=payrail_app;Password=<app-password>" --project src/PayRail.Api
```

PayRail runs as **two processes**. Start both, in two terminals (or with F5 on each project):

```bash
dotnet run --project src/PayRail.Api       # 1. web API on http://localhost:5080: migrates + seeds a dev account
dotnet run --project src/PayRail.Worker    # 2. background worker: ingests files and pays them out
```

The API only accepts work. Without the worker, an uploaded batch stays `Uploaded`. Both projects share the same
user-secrets, so the connection strings above serve both. Uploaded files go to `.data/storage` in the repo, a folder
both processes read. With containers: `docker compose --profile app up -d` starts `api` and `worker`, and
`--scale worker=3` runs more workers.

Development config seeds tenant `11111111-…` (API key `dev-tenant-key`, roles Admin + Uploader + Viewer) with account
`22222222-2222-2222-2222-222222222222` holding KES 5,000,000, and four people to sign in as:

| Email | Roles |
| :--- | :--- |
| `admin@payrail.local` | Admin, Viewer |
| `uploader@payrail.local` | Uploader |
| `approver1@payrail.local`, `approver2@payrail.local` | Approver |

They share one password, which is a secret and lives in user-secrets. Set it once (12+ characters), with a stable
token signing key so sign-ins survive an API restart:

```bash
dotnet user-secrets set "DevSeed:UserPassword" "<choose-one>" --project src/PayRail.Api
dotnet user-secrets set "Auth:Jwt:SigningKey" "$(openssl rand -base64 48)" --project src/PayRail.Api
dotnet user-secrets list --project src/PayRail.Api     # to look the password up later
```

Without `DevSeed:UserPassword` no users are seeded (the API logs a warning).

Swagger UI is at <http://localhost:5080/swagger> (OpenAPI document: `/openapi/v1.json`). Click **Authorize** and either
enter `dev-tenant-key` as the API key, or call `POST /api/v1/auth/login` and paste the `accessToken` as the bearer
token. Batch creation also asks for an `Idempotency-Key`: use any new value per batch, and reuse it to see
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

### Web app

With the API and worker running, start the Nuxt app in a third terminal:

```bash
cd web
cp .env.example .env    # NUXT_PAYRAIL_API_BASE, and NUXT_SESSION_PASSWORD (openssl rand -base64 32)
npm install
npm run dev             # http://localhost:3000
```

Sign in with one of the seeded people. The browser talks only to the Nuxt server, which keeps the access token in an
encrypted httpOnly cookie and sends it to the API; the token never reaches page JavaScript.
See [docs/ARCHITECTURE.md §11](docs/ARCHITECTURE.md#11-web-app-web).

Logs use Serilog: a readable console in Development, JSON elsewhere. Change levels under `Serilog:MinimumLevel` in
appsettings, for example `"Override": { "PayRail": "Debug" }`.

The default provider is `chaos-mock`, a fake rail with weighted settled, accepted, rejected and unknown outcomes. Seq
(traces, metrics, logs over OTLP) is at http://localhost:5341.
