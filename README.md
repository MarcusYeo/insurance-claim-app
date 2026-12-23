# Chubb APAC — Insurance Claims Management MVP

A working motor and property claims platform for six APAC markets (**MY, SG, ID, TH, PH, VN**) with three role-based portals in one Angular application, a modular ASP.NET Core Claims API, PostgreSQL persistence, a transactional outbox, Kafka `claim-events`, and an idempotent Exposure Worker.

All amounts are reported in **MYR** using the configured RM1 exchange rates. Everything runs locally without Docker; an optional Docker Compose stack is used only for the end-to-end test in §10.

---

## 1. Architecture

```text
                         JWT-authenticated REST (/api/v1)
 ┌──────────────────────┐  ───────────────────────────────▶  ┌────────────────────────────────┐
 │ Angular SPA          │                                      │ Claims API (ASP.NET Core)      │
 │ Customer portal      │  ◀───────────────────────────────  │ Auth · Claims · Manager reads  │
 │ Officer portal       │                                      │ Outbox publisher               │
 │ Manager portal       │                                      └───────────┬────────────────────┘
 └──────────────────────┘                                                  │ EF Core
                                                                           ▼
                                                                ┌──────────────────────┐
                                                                │ PostgreSQL           │
                                                                │ chubb_claims         │
                                                                │ claims + outbox      │
                                                                └──────────┬───────────┘
                                                                           │ poll unpublished outbox rows
                                                                           ▼
                                                                ┌──────────────────────┐
                                                                │ Outbox Publisher     │──── publish ───▶ Kafka topic
                                                                │ BackgroundService    │                  claim-events
                                                                └──────────────────────┘                       │
                                                                                                               ▼
                                                                                                  ┌────────────────────────┐
                                                                                                  │ Exposure Worker        │
                                                                                                  │ idempotent consumer    │
                                                                                                  └───────────┬────────────┘
                                                                                                              │ upsert
                                                                                                              ▼
                                                                                                  ┌────────────────────────┐
                                                                                                  │ PostgreSQL             │
                                                                                                  │ chubb_exposure         │
                                                                                                  │ exposures + history    │
                                                                                                  └───────────▲────────────┘
                                                                                                              │ read-only
                                                                   Manager-only /api/v1/manager/exposure* ────┘
```

Key rules enforced **in the backend**:

- Every `/api/v1/manager/*` endpoint requires `CLAIMS_MANAGER`. Officers and customers receive `403 Forbidden`.
- Customers can only see their own policies, claims and documents; cross-customer claim access returns `404`.
- Officers can only access assigned claims (plus unassigned `NEW` claims in the queue for review/pickup). Another officer's claim returns `403`.
- Customers never receive reserve or outstanding exposure fields.
- Consolidated reserve, payment and liability exposure information is **Claims Manager only**.

### Project structure

```text
insurance-claim-app/
├─ backend/
│  ├─ Chubb.Claims.sln
│  ├─ global.json                         # xUnit v3 / Microsoft.Testing.Platform runner
│  ├─ src/
│  │  ├─ Chubb.Contracts/                 # claim event contracts + MYR FX converter
│  │  ├─ Chubb.Exposure.Data/             # exposure entities, DbContext, migration
│  │  ├─ Chubb.Claims.Api/                # modular monolith REST API + outbox publisher
│  │  │  ├─ Auth/ Common/ Controllers/ Data/ Domain/ Dtos/ Outbox/ Services/
│  │  │  └─ Data/Migrations/              # EF Core Claims migration
│  │  └─ Chubb.Exposure.Worker/           # Kafka consumer + exposure projector
│  └─ tests/Chubb.Claims.Tests/           # xUnit v3 API integration + unit tests
├─ frontend/                              # Angular 20 + Angular Material, three lazy portals
├─ database/init-databases.sql            # role + database bootstrap script
├─ scripts/                               # local PostgreSQL, Kafka, app launchers and Docker e2e runner
├─ docs/                                  # architecture, rules, deployment, resilience, API, database, testing
├─ docker-compose.e2e.yml                 # isolated Postgres + Kafka for the end-to-end test only
├─ AI_JOURNAL.md                          # AI collaboration record: requests, decisions, review
├─ .gitignore
└─ README.md
```

---

## 2. Prerequisites

| Component | Tested version | Notes |
|---|---|---|
| .NET SDK | 10.0.405 | Builds API, Worker and tests |
| Node.js / npm | 22.x / 10.x | Angular 20 |
| PostgreSQL | 18.6 | Local install; scripts use port **5433** for a workspace-local cluster |
| Apache Kafka | 4.x (KRaft, combined broker/controller) | Installed at `C:\Kafka`; Java 21 |
| Angular CLI | Not required globally | `npm start` uses the local project CLI |

Ports used: **5433** PostgreSQL, **9092** Kafka, **5080** Claims API, **4200** Angular, **5080/swagger** Swagger UI.

---

## 3. Quick start (Windows / PowerShell)

Run from the repository root:

```powershell
# 1. Local PostgreSQL cluster on port 5433 (role chubb / password chubb_dev, databases chubb_claims + chubb_exposure)
.\scripts\setup-local-db.ps1

# 2. Local Kafka broker on port 9092 using workspace-local KRaft storage
.\scripts\start-kafka.ps1

# 3. Open three PowerShell windows: Claims API, Exposure Worker and Angular dev server
#    (installs frontend npm packages automatically on first run)
.\scripts\start-apps.ps1
```

Open **http://localhost:4200** and sign in with one of the demo accounts below. Swagger UI is at **http://localhost:5080/swagger**.

> The first API start automatically applies EF Core migrations and seeds the demo data. The outbox publisher then sends the seeded events to Kafka; the Exposure Worker projects them within a few seconds.

### Manual startup (equivalent commands)

Use separate terminals, in this order:

```powershell
# Terminal 1 — local PostgreSQL (if not using the script)
& "C:\Program Files\PostgreSQL\18\bin\pg_ctl.exe" -D "C:\Development\insurance-claim-app\.local\pgdata" -l "C:\Development\insurance-claim-app\.local\pg.log" -o "-p 5433" start

# Terminal 2 — Kafka (script prepares workspace-local config/storage and sets KAFKA_HEAP_OPTS)
.\scripts\start-kafka.ps1

# Terminal 3 — Claims API  → http://localhost:5080
cd backend
dotnet run --project src/Chubb.Claims.Api

# Terminal 4 — Exposure Worker
cd backend
dotnet run --project src/Chubb.Exposure.Worker

# Terminal 5 — Angular      → http://localhost:4200
cd frontend
npm install
npm start
```

### Using an existing PostgreSQL instance (for example port 5432)

1. Run `database/init-databases.sql` as a PostgreSQL superuser:
   ```powershell
   psql -h localhost -p 5432 -U postgres -f database/init-databases.sql
   ```
2. Update `ConnectionStrings:ClaimsDb` and `ConnectionStrings:ExposureDb` in:
   - `backend/src/Chubb.Claims.Api/appsettings.json`
   - `backend/src/Chubb.Exposure.Worker/appsettings.json`
   
   Change `Port=5433` to your port (and credentials if different).
3. Tests default to port 5433; override with the `CHUBB_TEST_ADMIN_CONN` environment variable if needed.

### EF Core migrations

- Claims migration: `backend/src/Chubb.Claims.Api/Data/Migrations/20261221150922_InitialCreate.cs` — applied automatically by the API at startup.
- Exposure migration: `backend/src/Chubb.Exposure.Data/Migrations/20261221151000_InitialCreate.cs` — applied automatically by the Worker at startup.
- Create future Claims migrations:
  ```powershell
  cd backend
  dotnet ef migrations add <Name> --project src/Chubb.Claims.Api --startup-project src/Chubb.Claims.Api --output-dir Data/Migrations
  ```
- Manual database update for Claims: `dotnet ef database update --project src/Chubb.Claims.Api --startup-project src/Chubb.Claims.Api`

### Kafka configuration

- Broker: `localhost:9092` (KRaft combined mode).
- Topic: `claim-events` (single partition, created automatically by the publisher/worker).
- API producer: `Kafka:BootstrapServers`, `Kafka:Topic`, `Kafka:ClientId` in `Chubb.Claims.Api/appsettings.json`.
- Worker consumer: `Kafka:GroupId = chubb-exposure-worker`, `AutoOffsetReset = Earliest`, manual offset commit after the projection transaction commits.
- On Windows, `kafka-server-start.bat` calls `wmic` unless `KAFKA_HEAP_OPTS` is set. `scripts/start-kafka.ps1` sets `KAFKA_HEAP_OPTS=-Xmx1G -Xms1G` to avoid this.

---

## 4. Demo credentials

| Role | Name | Email | Password | Notes |
|---|---|---|---|---|
| Customer | Aisha Rahman | `aisha.rahman@example.com` | `Customer@123` | Malaysia · active motor + property + one expired motor policy |
| Customer | Minh Tran | `minh.tran@example.com` | `Customer@123` | Vietnam · motor + property |
| Customer | Putri Santoso | `putri.santoso@example.com` | `Customer@123` | Indonesia · property |
| Customer | James Wong | `james.wong@example.com` | `Customer@123` | Singapore · motor |
| Customer | Anan Suksawat | `anan.suksawat@example.com` | `Customer@123` | Thailand · motor + property |
| Customer | Maria Santos | `maria.santos@example.com` | `Customer@123` | Philippines · motor + property |
| Claims Officer | Daniel Lim | `daniel.lim@chubb.com` | `Officer@123` | Approval limit **MYR 50,000** |
| Claims Officer | Priya Nair | `priya.nair@chubb.com` | `Officer@123` | Approval limit **MYR 25,000** |
| Claims Officer | Kenji Sato | `kenji.sato@chubb.com` | `Officer@123` | Approval limit **MYR 15,000** |
| Claims Manager | Sarah Tan | `sarah.tan@chubb.com` | `Manager@123` | APAC oversight, exposure, assignment |

The login page also has one-click demo account buttons.

### Seeded data

- 11 policies across six markets (motor, property, expired).
- 15 claims covering `NEW`, `ASSIGNED`, `UNDER_ASSESSMENT`, `PENDING_INFORMATION`, `CUSTOMER_RESPONDS`, `PENDING_APPROVAL`, `APPROVED`, `SETTLEMENT`, `PAID` (partial), `SETTLED` and `REJECTED`.
- Sample downloadable PDF documents, reserve history, assessments, payments, activity timelines, and seeded outbox events.
- Seeded claims cover high-value and overdue scenarios so dashboards and charts are populated immediately.

---

## 5. Role permissions

| Feature | Customer | Claims Officer | Claims Manager |
|---|---|---|---|
| Login and view profile | ✓ | ✓ | ✓ |
| View own policies | ✓ | — | — |
| Submit claims | ✓ | — | — |
| Upload documents | ✓ | ✓ | ✓ |
| Track claims | ✓ (own) | ✓ (assigned/queue) | ✓ (all) |
| Review claim documents | — | ✓ | ✓ |
| Assess claims | — | ✓ | ✓ |
| Request information | — | ✓ (assigned only) | — |
| Update estimated reserves | — | ✓ (assigned) | ✓ |
| Approve / reject claims | — | ✓* (delegated limit) | ✓ (any amount) |
| Record payments | — | ✓ (assigned) | — |
| Assign / reassign claims | — | — | ✓ |
| View personal workload | — | ✓ | ✓ |
| View team workload / performance | — | — | ✓ |
| View liability exposure | **NO** | **NO** | ✓ |
| View consolidated reserves / payments / financial reports | **NO** | **NO** | ✓ |

\* An officer approval above their delegated limit (converted to MYR) returns `403 Forbidden` with an escalation message; a Claims Manager can approve it.

Backend enforcement is via `[Authorize(Roles = ...)]` on controllers/actions plus service-level ownership/assignment checks. Frontend guards and navigation are convenience only. The Claims Officer navigation contains **no** manager/exposure pages and never calls manager endpoints.

---

## 6. API overview (`/api/v1`)

Swagger/OpenAPI: `http://localhost:5080/swagger` · JSON: `http://localhost:5080/swagger/v1/swagger.json`

Errors use consistent `application/problem+json` responses with `title`, `status`, `detail`, `instance` and `traceId`. Lists are paginated (`page`, `pageSize`, `items`, `totalCount`, `totalPages`).

### Authentication
- `POST /api/v1/auth/login`
- `GET /api/v1/auth/me`

### Customer
- `GET /api/v1/customers/me`
- `GET /api/v1/customers/me/dashboard`
- `GET /api/v1/policies/my?type=MOTOR|PROPERTY`
- `GET /api/v1/claims/my?status=&page=&pageSize=`
- `POST /api/v1/claims`
- `GET /api/v1/claims/{id}` — role-aware response (customers never receive reserve/exposure)
- `POST /api/v1/claims/{id}/documents` — `multipart/form-data` (`file`, `documentType`; max 10 MB)
- `GET /api/v1/claims/{id}/documents/{documentId}/download`
- `POST /api/v1/claims/{id}/additional-information`

### Claims Officer (and shared manager actions)
- `GET /api/v1/claims/queue` — unassigned `NEW` claims, filters: `claimType`, `market`, `priority`, `search`, `dateFrom`, `dateTo`
- `GET /api/v1/claims/assigned` — filters: `status`, `claimType`, `market`, `priority`, `overdue`, `search`, `dateFrom`, `dateTo`
- `GET /api/v1/claims/officer/dashboard` — counts only, no consolidated financial figures
- `POST /api/v1/claims/{id}/pickup`
- `POST /api/v1/claims/{id}/assess` — save assessment or `submitForApproval: true`
- `POST /api/v1/claims/{id}/request-information`
- `POST /api/v1/claims/{id}/reserve`
- `POST /api/v1/claims/{id}/approve`
- `POST /api/v1/claims/{id}/reject`
- `POST /api/v1/claims/{id}/settlement`
- `POST /api/v1/claims/{id}/payments`
- `POST /api/v1/claims/{id}/assign` — **Claims Manager only**

### Claims Manager (all require `CLAIMS_MANAGER`)
- `GET /api/v1/manager/dashboard`
- `GET /api/v1/manager/workload`
- `GET /api/v1/manager/performance?from=&to=`
- `GET /api/v1/manager/claims` — filters: `status`, `market`, `claimType`, `priority`, `assignedOfficerId`, `unassigned`, `overdue`, `search`, `dateFrom`, `dateTo`
- `GET /api/v1/manager/officers`
- `GET /api/v1/manager/exposure`
- `GET /api/v1/manager/exposure/history?days=&eventType=&market=&claimId=&page=&pageSize=`

---

## 7. Claim workflow

```text
SUBMITTED → NEW → ASSIGNED → UNDER_ASSESSMENT
                                  │
                 ┌────────────────┴─────────────────┐
                 ▼                                  ▼
        PENDING_INFORMATION                     ASSESSED
                 │                                  │
                 ▼                                  ▼
        CUSTOMER_RESPONDS → (assessment)     PENDING_APPROVAL
                                                    │
                                      ┌─────────────┴─────────────┐
                                      ▼                           ▼
                                   APPROVED                    REJECTED
                                      │
                                      ▼
                                  SETTLEMENT → PAID → SETTLED
```

- Submission records `SUBMITTED` and `NEW` activity entries and enters the incoming queue.
- Pickup is atomic (`ExecuteUpdate` guarded by `AssignedOfficerId IS NULL AND Status = NEW`), so two officers cannot pick up the same claim.
- Assessment can be saved repeatedly; submitting for approval records `ASSESSED` then `PENDING_APPROVAL`.
- Requesting information moves the claim to `PENDING_INFORMATION`; the customer's response moves it to `CUSTOMER_RESPONDS`; the next assessment resumes `UNDER_ASSESSMENT`.
- Approval sets `ApprovedAmount` and aligns the estimated reserve to the approved amount.
- Rejection sets reserve and approved amount to `0`, clearing exposure.
- Settlement can be started explicitly (`APPROVED → SETTLEMENT`). Recording a first payment from `APPROVED` also initiates settlement automatically.
- Partial payments keep the claim in `PAID`; the payment that clears the remaining balance records `PAID` then `SETTLED`.
- Every status change/action is stored in `claim_activities` with timestamp and responsible user.

---

## 8. Transactional outbox, Kafka and exposure

### Outbox

- Financial transitions add an `OutboxEvent` row in the **same EF Core `SaveChanges` transaction** as the claim update: `ClaimSubmitted`, `ReserveChanged`, `ClaimApproved`, `ClaimRejected`, `PaymentMade`, `ClaimSettled`.
- `OutboxPublisherHostedService` polls due rows by identity `Sequence`, publishes each event to Kafka, and marks `PublishedAt` only after broker acknowledgement.
- Failed publishes increment `Attempts`, record `LastError`, and back off exponentially (`NextAttemptAt`) up to `Outbox:MaxRetryDelaySeconds`.
- Kafka is never called inside the business transaction.

### Event snapshot and ordering

Each event carries a complete snapshot: `EventId`, `ClaimId`, `ClaimNumber`, `Version`, `Market`, `ClaimType`, `Status`, `Currency`, `ClaimedAmount`, `EstimatedReserve`, `ApprovedAmount`, `TotalPaid`, `OutstandingExposure`, `OccurredAt`. Every financial transition increments the claim `Version`, so event versions per claim are strictly increasing.

### Exposure Worker

- Consumes `claim-events` with manual offset commit.
- `ProcessedEvents` (primary key `EventId`) makes consumption idempotent — duplicate Kafka deliveries are skipped.
- Stale snapshots (`payload.Version <= projected.Version`) are ignored, protecting against out-of-order processing.
- Updates `exposures` (latest snapshot per claim, original currency + MYR) and appends `exposure_history`.
- Maintains its **own PostgreSQL database** (`chubb_exposure`), not exposed to Angular. Only manager-only Claims API endpoints read it.

### Calculation and FX

```text
Outstanding exposure = Current reserve − Total payments made
```

| Currency | Units per RM1 (MYR) |
|---|---|
| MYR | 1.0 |
| SGD | 0.3106 |
| IDR | 4393 |
| THB | 8.1537 |
| PHP | 15.3178 |
| VND | 6230 |

Conversion to MYR: `amount / rate` (for example, SGD 1,000 = MYR 3,219.58). Configured in both `appsettings.json` files under `ExchangeRates`.

Manager exposure views show the last successful projection timestamp because Kafka processing is asynchronous.

---

## 9. Angular application

One Angular 20 application using Angular Material, lazy-loaded portal routes, reactive forms, a JWT HTTP interceptor and role guards. Local fonts/icons are bundled (no runtime CDN requirement).

- **Customer portal:** dashboard, profile, policies (All/Motor/Property filters, eligibility), submit claim (policy ownership/active/date/type/amount validation), my claims, claim detail with progress tracker, assessment updates, document upload/download, information-request response, decision and payment information.
- **Claims Officer portal:** dashboard (assigned, queue, under assessment, pending documents, pending approval, overdue, high-value counts and authority limit), incoming queue with filters and atomic pickup, assigned claims with filters, claim workspace (overview/documents/activity, assessment & decision, reserves & payments, settlement and payment recording). **No exposure navigation, no manager links, no consolidated financial figures.**
- **Claims Manager portal:** management dashboard with 10 metrics and six charts (status, market, motor vs property, workload, processing performance, exposure trend), all claims register, assignment board (assign/reassign), team workload, staff performance, liability exposure (summary, market, claim type, status, individual claims), claims analytics, exposure history with trend and event log.

API base URL: `frontend/src/app/core/api.config.ts` (default `http://localhost:5080/api/v1`).

Build: `cd frontend && npm run build`.

---

## 10. Testing (xUnit v3)

Tests use **xUnit v3** (`xunit.v3.mtp-v2`) with Microsoft.Testing.Platform and `WebApplicationFactory<Program>`. The fixture creates isolated PostgreSQL databases per run, starts the API with the real seed data, projects seeded outbox events through the real `ExposureProcessor`, and drops the databases afterwards.

Requirements: local PostgreSQL reachable with the default admin connection (or set `CHUBB_TEST_ADMIN_CONN`):

```text
Host=localhost;Port=5433;Database=postgres;Username=chubb;Password=chubb_dev
```

Run:

```powershell
cd backend
dotnet test Chubb.Claims.sln
```

Current result on the local PostgreSQL cluster: **111 passed, 0 failed** (106 behaviour tests + 5 architecture rule tests). All test methods follow the `Given_..._When_..._Then_...` naming pattern.

### Docker Compose end-to-end test (optional)

An isolated PostgreSQL 18 + Kafka 4.1 stack (`docker-compose.e2e.yml`, ports 55433/59092) exercises the real API, Worker, databases and broker end to end: submit → pickup → assess → approve → full payment → settlement → exposure projection → history → customer final view. The test is opt-in (`Assert.Skip` unless `CHUBB_E2E_BASE_URL` is set), so normal local development still needs no Docker.

```powershell
.\scripts\run-e2e-docker.ps1            # starts the stack + API + Worker, runs the suite, tears down
.\scripts\run-e2e-docker.ps1 -KeepUp    # leaves the stack running and writes logs under .local/e2e/
```

Verified result: **112 passed, 0 failed, 0 skipped** (111 above + 1 Docker Compose full-lifecycle test).

Frontend boundary check (no dependencies needed):

```powershell
cd frontend
npm run check:boundaries
```

The full sprint scenarios, defects, fixes, ambiguities and risks are documented in [`docs/BUSINESS_TESTING_REPORT.md`](docs/BUSINESS_TESTING_REPORT.md).

Coverage includes:

- JWT login, `/auth/me`, tampered token and unauthenticated `401`.
- Mandatory role matrix: customer own claims `200`, another customer's claim `404`, officer assigned claims `200`, officer manager dashboard/exposure/exposure-history `403`, manager dashboard/exposure/workload `200`, customer/officer manager APIs `403`.
- Policy ownership, expired policy, incident outside coverage/future date, claim-type mismatch, amount/description/coverage-limit validation, motor and property submission.
- Atomic pickup conflict, manager assign/reassign, officer assignment forbidden, previous officer losing access.
- Assessment, information request/customer response, reserve updates, approval, delegated-limit escalation, rejection clearing exposure.
- Partial and final payments, overpayment rejection, duplicate payment reference, automatic settlement, payment-role restrictions.
- Transactional outbox rows, event types/versions/snapshots, publisher success, publish failure/retry/backoff.
- FX conversion, exposure calculation, partial/final payment exposure, duplicate event idempotency, stale-version rejection.
- Customer responses never include reserve or outstanding exposure fields.

---

## 11. Configuration reference

| Setting | Default | Location |
|---|---|---|
| API URL | `http://localhost:5080` | `Chubb.Claims.Api/appsettings.json` (`Urls`) |
| Claims DB | `Host=localhost;Port=5433;Database=chubb_claims;Username=chubb;Password=chubb_dev` | API appsettings |
| Exposure DB | `Host=localhost;Port=5433;Database=chubb_exposure;Username=chubb;Password=chubb_dev` | API + Worker appsettings |
| JWT issuer / audience / expiry | `Chubb.Claims.Api` / `Chubb.Claims.Client` / 480 min | API appsettings |
| JWT signing key | demo key — **replace in production** | `Jwt:SigningKey` |
| Kafka | `localhost:9092`, topic `claim-events` | API + Worker appsettings |
| Outbox | enabled, poll 1000 ms, batch 25, max retry delay 30 s | API appsettings |
| Uploads | `App_Data/uploads`, max 10 MB | API appsettings (`Storage`) |
| Manager approval ceiling | `1,000,000.00` MYR; overrides require justification | API appsettings (`Authorization`) |
| CORS | `http://localhost:4200`, `http://127.0.0.1:4200` | API appsettings |
| Reporting currency / rates | MYR + six APAC currencies | API + Worker appsettings |
| Angular API base | `http://localhost:5080/api/v1` | `frontend/src/app/core/api.config.ts` |

---

## 12. Resetting demo data

To return to the clean seeded state:

1. Stop the Claims API and Exposure Worker.
2. Drop and recreate both databases (PowerShell):
   ```powershell
   $env:PGPASSWORD = 'chubb_dev'
   psql -h localhost -p 5433 -U chubb -d postgres -c 'DROP DATABASE IF EXISTS chubb_claims WITH (FORCE);' -c 'DROP DATABASE IF EXISTS chubb_exposure WITH (FORCE);' -c 'CREATE DATABASE chubb_claims OWNER chubb;' -c 'CREATE DATABASE chubb_exposure OWNER chubb;'
   ```
3. Start the API (migrates + seeds), then the Worker (migrates exposure DB and projects the new outbox events).

---

## 13. Troubleshooting

- **Login fails / CORS error in browser:** ensure the API is on `http://localhost:5080` and open Angular at `http://localhost:4200` or `http://127.0.0.1:4200` (both are allowed). Restart the API after changing CORS settings.
- **Kafka will not start on Windows:** use `scripts/start-kafka.ps1`; it sets `KAFKA_HEAP_OPTS` to avoid the `wmic` lookup, uses workspace-local storage (`.local/kafka-data`) and formats KRaft storage with `--standalone`.
- **Exposure page is empty or zero:** check Kafka is on `9092`, the Worker is running, and the API outbox publisher has published rows (`outbox_events."PublishedAt"`). The Worker logs `Projected ...` lines as it consumes.
- **Manager exposure returns 503:** the Exposure Worker database is unreachable. Start PostgreSQL and the Worker.
- **Officer gets 403 approving a claim:** the approved amount exceeds the officer's delegated MYR limit. Assign the claim to a manager or have a Claims Manager approve it.
- **Database port conflict:** the workspace-local cluster uses 5433 so it can run alongside a standard PostgreSQL service on 5432. Update connection strings if you prefer 5432.
- **Swagger:** `http://localhost:5080/swagger` (use the Authorize button with the JWT returned by `POST /api/v1/auth/login`).

---

## 14. Scope notes

- This is an MVP focused on the end-to-end claim lifecycle. Insurance purchasing, quotations, premium calculation and underwriting are intentionally out of scope; policies are seeded and assigned to customers.
- The JWT signing key, demo passwords and local file storage are for local demonstration and must be replaced/hardened for production.
- Kafka is used only for asynchronous exposure projection; all synchronous claim operations remain in the Claims API.

---

## 15. Documentation index

| Document | What it covers |
|---|---|
| [`docs/ARCHITECTURE-MAP.md`](docs/ARCHITECTURE-MAP.md) | Mentor-style map: overview, source map, feature flows, beginner code explanations, modification guide, learning plan |
| [`docs/SYSTEM-ARCHITECTURE.md`](docs/SYSTEM-ARCHITECTURE.md) | Implemented system architecture, components, data flow and failure modes |
| [`docs/ARCHITECTURE-RULES.md`](docs/ARCHITECTURE-RULES.md) | Layering rules, enforcement tests, boundary script and code-review checklist |
| [`docs/DEPLOYMENT-DECISIONS.md`](docs/DEPLOYMENT-DECISIONS.md) | Proposed production decisions: JWT key rotation, managed PostgreSQL choice, secret storage, topology |
| [`docs/RESILIENCE.md`](docs/RESILIENCE.md) | Failure scenarios (Kafka down, duplicate/stale/invalid events, projection DB outage, concurrency) and mitigations |
| [`docs/API-DOCUMENTATION.md`](docs/API-DOCUMENTATION.md) | Endpoint inventory, conventions, schemas and a worked `approve` example with curl/Postman snippets |
| [`docs/DATABASE-DESIGN.md`](docs/DATABASE-DESIGN.md) | Tables, relationships, indexes and constraints for both databases |
| [`docs/BUSINESS_TESTING_REPORT.md`](docs/BUSINESS_TESTING_REPORT.md) | Business testing sprints, defects, fixes, ambiguities and acceptance evidence |
| [`AI_JOURNAL.md`](AI_JOURNAL.md) | Timestamped AI collaboration record: requests, alternatives, decisions, code review and verification ledger |
