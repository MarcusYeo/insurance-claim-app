# Chubb APAC Claims — Architecture Map & Mentor Guide

**Verified against the source on 22 December 2026.** Every path, class, endpoint and behaviour below was read from the repository. No application code was changed to produce this document.

This guide is written for a developer who inherited an AI-built codebase and wants to understand it well enough to change it safely. It starts with the big picture, then zooms into files, flows, code and exercises.

---

## 0. The one-paragraph summary

This is a **motor and property insurance claims management MVP** for six APAC markets (MY, SG, ID, TH, PH, VN). It has three role-based portals in a single **Angular 20** single-page app (Customer, Claims Officer, Claims Manager). They talk over REST to an **ASP.NET Core (.NET 10)** API that owns the claim lifecycle and stores everything in **PostgreSQL** through **EF Core**. Every financially relevant change also writes an **outbox event** in the same database transaction; a background publisher forwards those events to **Kafka**, and a separate **Exposure Worker** consumes them and maintains a second database that holds each claim's outstanding liability exposure in MYR. Only the Claims Manager portal can read that projection.

The architecture is deliberately more sophisticated than the UI requires. The interesting parts to learn from are: **role/ownership authorization in the service layer**, the **transactional outbox**, and the **idempotent, version-guarded Kafka consumer**.

---

## 1. Project Overview

### 1.1 What the application does

| Portal | Users can... |
|---|---|
| **Customer** | Sign in, view profile, view own policies (motor/property), submit a claim against an active policy, upload/download documents, track claim status, respond to information requests |
| **Claims Officer** | See their dashboard, browse the unassigned `NEW` queue, pick up a claim atomically, view assigned claims, assess, request information, update reserve, approve (within delegated MYR limit) or reject, start settlement, record payments |
| **Claims Manager** | Everything above across all claims, plus assign/reassign claims, view team workload and staff performance, view all claims, and view consolidated **liability exposure** and **exposure history** (read from the async projection) |

Out of scope (confirmed in README and code): buying policies, quotes, premiums, underwriting, real payment gateways, email/SMS, malware scanning, Docker, CI.

### 1.2 Technology stack (verified from project files)

| Layer | Technology | Evidence |
|---|---|---|
| Frontend | Angular `^20.3.0`, Angular Material `^20.2.14`, RxJS `~7.8.0`, TypeScript `~5.9.2`; standalone components, signals, reactive forms, lazy routes | `frontend/package.json` |
| Charts | Hand-built Angular SVG components (`bar-chart`, `donut-chart`, `trend-chart`) — no chart library | `frontend/src/app/shared/` |
| API | ASP.NET Core Web API, `net10.0`; controllers, JWT bearer auth, Swagger (Swashbuckle 9), problem-details errors | `Chubb.Claims.Api.csproj`, `Program.cs` |
| ORM / DB | EF Core 10 + Npgsql 10, PostgreSQL 18 local cluster on port **5433** | `Program.cs`, `appsettings.json` |
| Messaging | Kafka 4.x KRaft on port **9092**, Confluent.Kafka `2.16.0`, topic `claim-events` (1 partition) | `KafkaEventPublisher.cs`, `KafkaConsumerService.cs` |
| Worker | .NET 10 `BackgroundService` (`Host.CreateApplicationBuilder`) | `Chubb.Exposure.Worker/Program.cs` |
| Documents | Local filesystem `App_Data/uploads`, metadata in PostgreSQL | `ClaimService.cs`, `StorageOptions` |
| Tests | xUnit v3 (`xunit.v3.mtp-v2`), Microsoft.Testing.Platform, `WebApplicationFactory<Program>` | `global.json`, `Chubb.Claims.Tests` |
| Local ops | PowerShell scripts for DB, Kafka, app startup; **no Docker** | `scripts/` |

### 1.3 Runtime topology

| Component | Where it runs | Default address |
|---|---|---|
| Angular dev server | `npm start` in `frontend/` | `http://localhost:4200` |
| Claims API | `dotnet run --project src/Chubb.Claims.Api` | `http://localhost:5080` (Swagger at `/swagger`) |
| Exposure Worker | `dotnet run --project src/Chubb.Exposure.Worker` | no HTTP port |
| PostgreSQL | local cluster started by `scripts/setup-local-db.ps1` | `localhost:5433` |
| Kafka | local KRaft broker started by `scripts/start-kafka.ps1` | `localhost:9092` |

### 1.4 Repository layout

```text
insurance-claim-app/
├─ README.md                         # setup, demo accounts, feature and API overview
├─ .gitignore                        # ignores .local/, bin/obj, node_modules, App_Data, .workbuddy-ai/
├─ backend/
│  ├─ Chubb.Claims.sln               # solution with API, Worker, Contracts, Exposure.Data, Tests
│  ├─ global.json                    # Microsoft.Testing.Platform test runner
│  ├─ src/
│  │  ├─ Chubb.Contracts/            # shared event payload + FX conversion
│  │  ├─ Chubb.Exposure.Data/        # exposure entities, DbContext, migration
│  │  ├─ Chubb.Claims.Api/           # REST API, business logic, outbox publisher, seeding
│  │  └─ Chubb.Exposure.Worker/      # Kafka consumer + exposure projector
│  └─ tests/Chubb.Claims.Tests/      # 106 xUnit test cases + fixture
├─ database/init-databases.sql       # creates role chubb + DBs chubb_claims, chubb_exposure
├─ docs/                             # architecture, API, database design, business testing report
├─ frontend/                         # Angular 20 SPA (3 lazy portals)
└─ scripts/                          # setup-local-db.ps1, start-kafka.ps1, start-apps.ps1
```

### 1.5 Roles and seeded accounts

Seeded by `backend/src/Chubb.Claims.Api/Services/DbSeeder.cs` on first API start (it exits early if any user already exists).

| Role | Example account | Password | Notes |
|---|---|---|---|
| `CUSTOMER` | `aisha.rahman@example.com` | `Customer@123` | 6 customers across 6 markets, 11 policies total |
| `CLAIMS_OFFICER` | `daniel.lim@chubb.com` | `Officer@123` | limits: Daniel 50,000 / Priya 25,000 / Kenji 15,000 MYR |
| `CLAIMS_MANAGER` | `sarah.tan@chubb.com` | `Manager@123` | Sarah Tan |

15 seeded claims cover every lifecycle stage; each seeded claim gets one final-state outbox event so the exposure projection is populated after the Worker starts.

---

## 2. Architecture

### 2.1 System diagram

```text
 Customer / Officer / Manager browser
              │  HTTP (Angular SPA, :4200)
              ▼
 ┌─────────────────────────────────────────────┐
 │ Angular 20 SPA                              │
 │ login · role guards · JWT interceptor       │
 │ customer / officer / manager portals        │
 │ shared claim workspace · ApiService         │
 └───────────────────┬─────────────────────────┘
                     │ REST /api/v1 + Bearer JWT
                     ▼
 ┌─────────────────────────────────────────────┐        ┌──────────────────────┐
 │ Chubb.Claims.Api (:5080)                    │───────▶│ App_Data/uploads     │
 │ Controllers → Services → EF Core            │ files  │ (claim documents)    │
 │ OutboxPublisherHostedService ──┐            │        └──────────────────────┘
 └───────────────┬─────────────────┼───────────┘
                 │ EF Core         │ publish (after commit)
                 ▼                 ▼
      ┌──────────────────┐   ┌──────────────────┐
      │ chubb_claims     │   │ Kafka            │
      │ claims + outbox  │   │ claim-events     │
      └──────────────────┘   └────────┬─────────┘
                                      │ consume (manual commit)
                                      ▼
                          ┌────────────────────────┐
                          │ Chubb.Exposure.Worker  │
                          │ idempotent projector   │
                          └───────────┬────────────┘
                                      │ EF Core upsert + history
                                      ▼
                          ┌────────────────────────┐
                          │ chubb_exposure         │◀── manager-only reads
                          │ exposures + history    │    via ExposureReadService
                          └────────────────────────┘
```

### 2.2 Frontend architecture

- **Bootstrap:** `frontend/src/main.ts` calls `bootstrapApplication(App, appConfig)`. `app.config.ts` registers the router, `HttpClient` with `authInterceptor`, animations and zone coalescing. `app.ts` is a one-line shell that renders `<router-outlet />`.
- **Routing:** `app.routes.ts` defines `/login` (guest guard) and three lazy route trees: `/customer/**`, `/officer/**`, `/manager/**`, each wrapped by `roleGuard([...])`. Unknown paths redirect to `/login`.
- **Portal shells:** each portal route tree loads `ShellComponent` (`shared/shell.component.ts`) as its layout. The sidebar items come from the `NAV_BY_ROLE` constant — the officer list intentionally contains only Dashboard, Incoming queue and My assigned claims.
- **Auth state:** `core/auth.service.ts` keeps a session (`accessToken`, `expiresAt`, `user`) in a signal, mirrored to `localStorage` under `chubb.claims.session`. It exposes `token`, `user`, `homeFor(role)` and auto-logs-out expired sessions.
- **HTTP:** `core/api.service.ts` is a thin typed wrapper around every API endpoint. `core/api.config.ts` holds `API_BASE = http://localhost:5080/api/v1` and the demo accounts shown on the login page.
- **Interceptor & guards:** `auth.interceptor.ts` adds `Authorization: Bearer <token>` to all non-login requests and logs the user out on `401`. `role.guard.ts` implements `roleGuard` and `guestGuard`.
- **Shared UI:** `shared/claim-workspace.component.ts` + `.html` is the officer and manager claim screen (tabs for overview/documents/activity, assessment, reserve, approval, rejection, assignment, settlement, payments). It computes which actions are available from role, assignment and status.
- **Styling:** global `styles.scss` plus component templates; fonts and Material icons are bundled locally via `@fontsource/inter` and `material-icons`.

### 2.3 Backend architecture (single project, folder-based modules)

`Chubb.Claims.Api` is one ASP.NET Core project organised by folder, not separate assemblies:

| Folder | Responsibility |
|---|---|
| `Program.cs` | Composition root: config validation, DI registrations, JWT auth, CORS, JSON enum strings, validation problem details, Swagger, startup migrate + seed, middleware pipeline, `/health` |
| `Controllers/` | HTTP surface only; each action calls one service method and returns the DTO |
| `Services/` | `ClaimService` (all lifecycle + ownership logic), `ManagerService` (manager KPIs from claims DB + exposure), `ExposureReadService` (reads exposure DB), `AuthService`, `JwtTokenService`, `ClaimMapper`, `OutboxFactory`, `DbSeeder` |
| `Domain/` | EF entities (`Entities.cs`), enums and status rules (`Enums.cs`) |
| `Data/` | `ClaimsDbContext` with table/index/precision configuration, design-time factory, migrations |
| `Dtos/` | Request and response shapes (`ClaimDtos.cs`, `ManagerDtos.cs`) |
| `Common/` | `ActorContext` (current user extracted from JWT claims), `ApiException`, `PagedResult`/`Paging`, `ExceptionHandlingMiddleware` |
| `Auth/` | `JwtOptions`, `KafkaOptions`, `OutboxOptions`, `StorageOptions`, `AuthorizationOptions` |
| `Outbox/` | `OutboxPublisher` (poll + publish + backoff), `OutboxPublisherHostedService`, `KafkaEventPublisher` |

**Request pipeline order** (`Program.cs` lines 172-185): `ExceptionHandlingMiddleware` → CORS → Swagger → Authentication → Authorization → Controllers → `/health`.

**Dependency injection** (`Program.cs` lines 32-51): DbContexts and services are scoped; `IEventPublisher`/`KafkaEventPublisher` and `OutboxPublisher` are singletons; the outbox hosted service is a `BackgroundService`; `TimeProvider.System` and `PasswordHasher<User>` are singletons.

### 2.4 Data architecture

Two PostgreSQL databases in the same cluster, intentionally separated:

**`chubb_claims` — system of record (written only by the API)**

| Table | Entity | Purpose |
|---|---|---|
| `users` | `User` | Login identity: email (unique), password hash, role enum, active flag |
| `customers` | `Customer` | Customer profile, 1:1 with user; owns policies and claims |
| `claims_officers` | `ClaimsOfficer` | Officer profile, 1:1 with user; holds `ApprovalLimitMyr` |
| `policies` | `Policy` | Policy number (unique), type, currency, coverage, dates, active flag |
| `claims` | `Claim` | Claim state and financials (`ClaimedAmount`, `EstimatedReserve`, `ApprovedAmount`, `TotalPaid`), assignment, status, priority, `Version`, `xmin` concurrency token |
| `claim_documents` | `ClaimDocument` | File metadata; bytes live on disk |
| `claim_assessments` | `ClaimAssessment` | Append-only assessment / info-request / decision records |
| `claim_payments` | `ClaimPayment` | Payments; `PaymentReference` is unique |
| `reserve_history` | `ReserveHistory` | Old/new reserve with reason and actor |
| `claim_activities` | `ClaimActivity` | Timeline of every action (from/to status, notes, actor, timestamp) |
| `outbox_events` | `OutboxEvent` | Pending Kafka events: `Sequence` identity, `EventType`, `AggregateId`, JSONB `Payload`, `PublishedAt`, `Attempts`, `NextAttemptAt`, `LastError` |

**`chubb_exposure` — read projection (written only by the Worker)**

| Table | Entity | Purpose |
|---|---|---|
| `exposures` | `ExposureRecord` | Latest snapshot per claim (PK `ClaimId`), original + MYR amounts, `Version`, timestamps |
| `exposure_history` | `ExposureHistoryRecord` | One row per projected event (PK `EventId`), immutable history |
| `processed_events` | `ProcessedEvent` | Idempotency ledger keyed by `EventId` |

EF Core migrations are applied automatically at startup: the API migrates `chubb_claims`; the Worker migrates `chubb_exposure`.

### 2.5 Authentication and authorization

**Authentication flow**

1. `POST /api/v1/auth/login` → `AuthController.Login` → `AuthService.LoginAsync`.
2. Email is normalised to lower case; user is loaded with `Customer`/`Officer`; password checked with `IPasswordHasher<User>` (ASP.NET Core Identity PBKDF2). Rehash on success if needed.
3. `JwtTokenService.CreateToken` issues an HMAC-SHA256 JWT containing `sub`/`nameidentifier`, `name`, `email`, `role` (`ClaimTypes.Role` and `role`), optional `customerId`, `officerId`, `market`. Issuer `Chubb.Claims.Api`, audience `Chubb.Claims.Client`, lifetime 480 minutes.
4. API validates issuer, audience, signature, lifetime with 30-second clock skew (`Program.cs` lines 53-86). 401/403 are returned as `application/problem+json`.
5. `ClaimsPrincipalExtensions.ToActor()` (`Common/ActorContext.cs`) converts the validated JWT into the `ActorContext` record (`UserId`, `Role`, `CustomerId`, `OfficerId`, `FullName`, `Email`) that every service method receives.

**Authorization is enforced twice**

| Layer | Mechanism |
|---|---|
| Controller | `[Authorize]` / `[Authorize(Roles = "...")]`; all `/api/v1/manager/*` require `CLAIMS_MANAGER` |
| Service | Ownership and assignment checks in `ClaimService`: customers get `404` for other customers' claims; officers get `403` for claims not assigned to them and not in the unassigned `NEW` queue; only the assigned officer can request information or record payments; only managers can assign |

Key role rules verified in code:

- Customers never receive reserve/exposure fields: `ClaimMapper.ToCustomerSummary/ToCustomerDetail` simply do not copy them.
- Officer approval: cannot exceed the latest positive assessment recommendation, and cannot exceed `ClaimsOfficer.ApprovalLimitMyr` converted to MYR; otherwise `403`.
- Manager approval: capped by `Authorization:ManagerApprovalLimitMyr` (1,000,000 MYR); overriding the recommendation requires justification, written into assessment notes and activity.
- Frontend guards and hidden navigation are convenience only; the API is the enforcement point.

### 2.6 Asynchronous exposure pipeline (outbox → Kafka → Worker)

This is the most distinctive part of the architecture. Full detail in §4.7 and §5.6-5.7.

- **Transactional outbox:** `ClaimService` adds an `OutboxEvent` row in the same `SaveChanges` as the business change. Event types: `ClaimSubmitted`, `ReserveChanged`, `ClaimApproved`, `ClaimRejected`, `PaymentMade`, `ClaimSettled`.
- **Publisher:** `OutboxPublisherHostedService` loops every `Outbox:PollIntervalMs` (1000 ms), calls `OutboxPublisher.PublishPendingAsync`, which selects up to 25 rows where `PublishedAt IS NULL AND NextAttemptAt <= now`, ordered by `Sequence`, publishes each to Kafka keyed by `ClaimId`, then marks `PublishedAt`. On failure it increments `Attempts`, stores `LastError`, and backs off the remaining batch exponentially (2, 4, 8, 16, 32 capped at 30 s).
- **Producer config:** `Acks.All`, idempotence enabled, 5 s message/socket timeouts. `EnsureTopicAsync` creates `claim-events` with 1 partition / replication 1 if missing.
- **Consumer:** `KafkaConsumerService` uses group `chubb-exposure-worker`, `AutoOffsetReset=Earliest`, auto-commit disabled, manual `consumer.Commit(result)` only after the projection succeeds or the message is deliberately discarded. Malformed JSON / invalid payloads are logged and skipped; transient errors retry every 2 s without committing.
- **Projector:** `ExposureProcessor.ProcessAsync` validates the payload, opens a DB transaction, skips duplicate `EventId` (idempotency), ignores events whose `Version <= existing.Version` (out-of-order protection, still recorded as processed), converts all amounts to MYR, upserts `exposures`, appends `exposure_history`, inserts `processed_events`, commits.
- **Read side:** `ExposureReadService` reads `chubb_exposure` only. It checks the `public.exposures` table exists (returns empty if not), and maps Npgsql/timeout failures to `503`.

### 2.7 External services and boundaries

| Service | Used for | Failure behaviour |
|---|---|---|
| PostgreSQL (`chubb_claims`) | All claim data | API cannot serve claims |
| PostgreSQL (`chubb_exposure`) | Manager exposure reads | Manager exposure/history (and manager dashboard, which calls exposure) return `503`; customer/officer claims APIs still work |
| Kafka | Async event transport | Claims still work; outbox rows accumulate and publisher retries; Worker retries its consume loop every 3 s |
| Local filesystem | Document bytes | Upload/download fails for that request |
| Swagger UI | API exploration | `/swagger` |

Not present (do not assume): payment gateway, email/SMS, object storage, malware scanning, Docker/Kubernetes, API gateway, distributed tracing, dead-letter topic, CI pipeline.

### 2.8 Cross-cutting conventions

- **Errors:** services throw `ApiException(status, detail)`; middleware maps it, EF concurrency conflicts, Postgres unique violations and unhandled exceptions to RFC 7807 `application/problem+json` with `traceId`.
- **Pagination:** `Paging.Normalize` clamps `page >= 1`, `pageSize` 1-100 (default 20); responses are `PagedResult<T>` with `items`, `page`, `pageSize`, `totalCount`, `totalPages`.
- **Money:** `decimal` with precision (18,2); all amounts also returned in MYR via `MoneyConverter.ToReporting(amount, currency, fx)` = `round(amount / rate, 2, AwayFromZero)`. Rates are "units of currency per 1 MYR": MYR 1, SGD 0.3106, IDR 4393, THB 8.1537, PHP 15.3178, VND 6230.
- **Time:** services use injected `TimeProvider` (`Now = timeProvider.GetUtcNow()`), which is what makes tests deterministic. One exception is noted in §6.4.
- **Enums as strings:** JSON serialization uses `JsonStringEnumConverter`; EF stores status/role/type enums as strings.

---

## 3. Source Code Map

### 3.1 Backend — `Chubb.Claims.Api`

| File | Responsibility |
|---|---|
| `Program.cs` | Entry point. Config validation, DI, JWT, CORS, Swagger, startup migrate + seed, pipeline, `/health` |
| `appsettings.json` | URLs, connection strings, JWT, FX rates, Kafka, outbox, storage, approval limit, CORS, seed flag |
| `Auth/Options.cs` | Strongly typed option classes for all config sections |
| `Auth/JwtTokenService.cs` | Builds and signs the JWT from a `User` + IDs + market |
| `Common/ActorContext.cs` | `ActorContext` record and `ClaimsPrincipal.ToActor()` |
| `Common/ApiContracts.cs` | `ApiException`, `PagedResult<T>`, `Paging.Normalize` |
| `Common/ExceptionHandlingMiddleware.cs` | Central exception → problem-details mapping and `WriteProblemAsync` helper |
| `Controllers/AuthController.cs` | `POST /auth/login`, `GET /auth/me` |
| `Controllers/CustomersController.cs` | Contains **two** controllers: `CustomersController` (`/api/v1/customers/me`, `/me/dashboard`) and `PoliciesController` (`/api/v1/policies/my`) |
| `Controllers/ClaimsController.cs` | All claim endpoints: my claims, submit, queue, assigned, officer dashboard, get by id, documents upload/download, additional info, pickup, assign, assess, request-info, reserve, approve, reject, settlement, payments |
| `Controllers/ManagerController.cs` | Manager-only reads: dashboard, workload, performance, claims, officers, exposure, exposure history |
| `Domain/Entities.cs` | `User`, `Customer`, `ClaimsOfficer`, `Policy`, `Claim`, `ClaimDocument`, `ClaimAssessment`, `ClaimPayment`, `ReserveHistory`, `ClaimActivity`, `OutboxEvent`; `Policy.CoversIncidentOn`, `Claim.OutstandingExposure` |
| `Domain/Enums.cs` | `UserRole`, `PolicyType`, `ClaimType`, `ClaimPriority`, `ClaimStatus`, `ClaimStatusRules` (overdue 7 days, high-value 25,000 MYR, terminal = REJECTED/SETTLED) |
| `Data/ClaimsDbContext.cs` | 11 `DbSet`s, table names, max lengths, indexes, unique constraints, precision, enum-as-string, `xmin` row version |
| `Data/Migrations/20261221150922_InitialCreate.cs` | Initial schema for `chubb_claims` |
| `Services/ClaimService.cs` | ~1,295 lines. All customer/officer/manager claim operations and authorization checks |
| `Services/ClaimMapper.cs` | Entity → DTO mapping; customer vs staff projections are separate methods |
| `Services/ManagerService.cs` | Manager dashboard KPIs, claims register filters, workload, performance, officer list |
| `Services/ExposureReadService.cs` | Reads `chubb_exposure`: summary/breakdowns/claim rows and history with daily trend |
| `Services/OutboxFactory.cs` | Builds `OutboxEvent` + `ClaimEventPayload` snapshot from a `Claim` |
| `Services/AuthService.cs` | Credential verification, rehash, `/auth/me` |
| `Services/DbSeeder.cs` | Idempotent demo seed: 10 users, 6 customers, 3 officers, 11 policies, 15 claims, assessments, payments, activities, documents, outbox events |
| `Outbox/OutboxPublisher.cs` | Batch polling/publishing/backoff + hosted service loop |
| `Outbox/KafkaEventPublisher.cs` | `IEventPublisher` implementation using Confluent.Kafka producer |

### 3.2 Backend — other projects

| Project / file | Responsibility |
|---|---|
| `Chubb.Contracts/ClaimEvents.cs` | `ClaimEventTypes` constants, `ClaimEventPayload` snapshot, shared JSON options |
| `Chubb.Contracts/ExchangeRates.cs` | `ExchangeRateOptions`, `MoneyConverter.GetRate/ToReporting` |
| `Chubb.Exposure.Data/ExposureEntities.cs` | `ExposureRecord`, `ExposureHistoryRecord`, `ProcessedEvent` |
| `Chubb.Exposure.Data/ExposureDbContext.cs` | Table names, keys, precision, indexes for `chubb_exposure` |
| `Chubb.Exposure.Data/Migrations/20261221151000_InitialCreate.cs` | Initial schema for `chubb_exposure` |
| `Chubb.Exposure.Worker/Program.cs` | Worker entry point: config, DI, migrate exposure DB, run host |
| `Chubb.Exposure.Worker/KafkaConsumerService.cs` | Topic ensure, consumer loop, deserialize, commit/retry/discard logic |
| `Chubb.Exposure.Worker/ExposureProcessor.cs` | Validation, duplicate/stale checks, FX, upsert + history + processed ledger in one transaction |
| `Chubb.Exposure.Worker/WorkerKafkaOptions.cs` | Kafka section options for the Worker |
| `Chubb.Exposure.Worker/InvalidClaimEventException.cs` | Signals a permanently invalid event (discard + commit) |

### 3.3 Backend tests — `backend/tests/Chubb.Claims.Tests`

| File | Focus |
|---|---|
| `ApiFixture.cs` | Per-run temp PostgreSQL databases, sets env config, boots `WebApplicationFactory<Program>`, projects seeded outbox events through the real `ExposureProcessor`, cleans up |
| `TestHelpers.cs` / `TestSupport.cs` | Login helpers, authenticated clients, JSON helpers, assertions |
| `AuthAndRoleTests.cs` | Login, `/auth/me`, tampered token, 401, role matrix |
| `ClaimSubmissionTests.cs` | Policy ownership, expired policy, dates, type mismatch, amount/description/coverage validation |
| `ClaimWorkflowTests.cs` | Pickup conflict, assign/reassign, assessment, info request/response, reserve, approve/reject, payments |
| `ExposureAndOutboxTests.cs` | Outbox rows, publisher success/failure/backoff, FX, exposure calculation, idempotency, stale versions |
| `Sprint1LifecycleTests.cs` … `Sprint6ResilienceTests.cs` | Regression suites from the business-testing sprints (lifecycle, financials, authorization, reliability, documents, resilience) |

Total test cases in source: **93 `[Fact]` + 13 `[InlineData]` = 106** (README reports 106 passing).

### 3.4 Frontend — `frontend/src`

| Path | Responsibility |
|---|---|
| `main.ts` | Browser bootstrap |
| `index.html` | Host page |
| `styles.scss` | Global design system / Material theme overrides |
| `app/app.ts` | Root component (`<router-outlet />`) |
| `app/app.config.ts` | Providers: router, HttpClient + interceptor, animations |
| `app/app.routes.ts` | Top-level lazy routes + guards |
| `app/core/api.config.ts` | `API_BASE` and demo accounts |
| `app/core/api.service.ts` | Typed methods for every endpoint |
| `app/core/auth.service.ts` | Session signal + localStorage + expiry + `homeFor` |
| `app/core/auth.interceptor.ts` | Bearer header, 401 logout |
| `app/core/role.guard.ts` | `roleGuard`, `guestGuard` |
| `app/core/models.ts` | TypeScript interfaces mirroring API DTOs |
| `app/core/format.ts` | Labels, money/date formatting, status/priority tones, error message extraction |
| `app/shared/shell.component.ts` | Sidebar/topbar layout, `NAV_BY_ROLE`, logout, responsive breakpoint |
| `app/shared/claim-workspace.component.ts/.html` | Shared officer/manager claim screen with action permissions and forms |
| `app/shared/bar-chart|donut-chart|trend-chart|metric-card.component.ts` | Lightweight SVG visualizations |
| `app/features/login/login.component.ts` | Sign-in + one-click demo accounts |
| `app/features/customer/*` | Routes + dashboard, profile, policies, claims list, submit claim, claim detail |
| `app/features/officer/*` | Routes + dashboard, queue, assigned |
| `app/features/manager/*` | Routes + dashboard, claims, assignment, workload, performance, exposure, analytics, exposure history |

### 3.5 Entry points

| Entry point | File | Starts |
|---|---|---|
| Browser app | `frontend/src/index.html` → `main.ts` → `App` → router | Angular SPA |
| Claims API | `backend/src/Chubb.Claims.Api/Program.cs` (`app.Run()`) | HTTP API + hosted outbox publisher |
| Exposure Worker | `backend/src/Chubb.Exposure.Worker/Program.cs` (`host.Run()`) | Kafka consumer hosted service |
| Database bootstrap | `database/init-databases.sql` + startup migrations | Schemas |
| Tests | `Chubb.Claims.Tests` via `dotnet test Chubb.Claims.sln` | Integration suite |

### 3.6 Suggested reading order (first hour)

1. `docs/SYSTEM-ARCHITECTURE.md` (accurate overview; one small file-layout nuance in §6.4).
2. `backend/src/Chubb.Claims.Api/Program.cs`.
3. `Domain/Entities.cs` + `Domain/Enums.cs`.
4. `Services/ClaimService.cs` — start with `SubmitClaimAsync`, then `PickupClaimAsync`, `ApproveClaimAsync`, `RecordPaymentAsync`.
5. `Services/OutboxFactory.cs` → `Outbox/OutboxPublisher.cs` → `KafkaEventPublisher.cs`.
6. `Chubb.Exposure.Worker/ExposureProcessor.cs` + `KafkaConsumerService.cs`.
7. Frontend: `app.routes.ts` → `core/auth.service.ts` → `core/api.service.ts` → `shared/claim-workspace.component.ts`.

---

## 4. Feature Flows

### 4.1 Login and session

| Step | Layer | File / method |
|---|---|---|
| 1 | UI | `login.component.ts` → `ApiService.login(email, password)` |
| 2 | HTTP | `POST /api/v1/auth/login` |
| 3 | API | `AuthController.Login` → `AuthService.LoginAsync` |
| 4 | DB | `users` (+ `customers`/`claims_officers`) lookup, password verify |
| 5 | API | `JwtTokenService.CreateToken` → token + expiry + user |
| 6 | UI | `AuthService.setSession` writes `localStorage` and signal; navigate to `homeFor(role)` |
| 7 | Later | `authInterceptor` attaches `Bearer`; API validates JWT; `ToActor()` builds `ActorContext`; `roleGuard` protects routes |

### 4.2 Customer submits a claim (and uploads a document)

| Step | Layer | File / method |
|---|---|---|
| 1 | UI | `customer-claim-new.component.ts` loads eligible policies (`GET /policies/my`), validates form, calls `ApiService.submitClaim` |
| 2 | HTTP | `POST /api/v1/claims` with `policyId`, `claimType`, `incidentDate`, `description`, `claimedAmount` |
| 3 | API | `ClaimsController.SubmitClaim` → `ClaimService.SubmitClaimAsync` |
| 4 | Validation | Policy exists and belongs to actor (404 otherwise); policy active and covers today; incident not in future and within policy dates; claim type matches policy type; description 10-4000 chars; amount > 0, ≤ 2 decimals, ≤ coverage limit |
| 5 | Compute | Priority from MYR value: ≥ 100,000 CRITICAL; ≥ 25,000 HIGH; else MEDIUM |
| 6 | DB write | New `Claim` status `NEW`, `Version=1`; two `ClaimActivity` rows (`SUBMITTED` then `NEW`); one `OutboxEvent` `ClaimSubmitted`; one `SaveChangesAsync` |
| 7 | Response | `CustomerClaimDetailDto` (no reserve/exposure fields) |
| 8 | Upload | `POST /claims/{id}/documents` (multipart) → `ClaimService.UploadDocumentAsync`: access check, non-empty, ≤ 10 MB, filename ≤ 260, extension in allowlist; writes file to `App_Data/uploads/<claimId:N>/<guid><ext>`; inserts `ClaimDocument` + activity; returns `DocumentDto` |
| 9 | Async | Outbox publisher publishes `ClaimSubmitted`; Worker creates exposure row (0 reserve, 0 exposure, status `NEW`) |

### 4.3 Assignment and pickup

**Manager assigns/reassigns**

- UI: `manager-assignment.component.ts` or the claim workspace → `POST /claims/{id}/assign` → `ClaimService.AssignClaimAsync`.
- Checks: actor must be `CLAIMS_MANAGER`; claim non-terminal; target officer active; not already assigned to that officer.
- Effect: sets `AssignedOfficerId`, `AssignedAt` (first time only), status `NEW`/`SUBMITTED` → `ASSIGNED` (other statuses unchanged), adds `Claim assigned`/`Claim reassigned` activity with optional notes. No outbox event (no financial change), no version bump.

**Officer picks up from queue**

- UI: `officer-queue.component.ts` or claim workspace → `POST /claims/{id}/pickup` → `ClaimService.PickupClaimAsync`.
- Mechanism: opens a transaction, then `ExecuteUpdateAsync` with `WHERE Id = @id AND AssignedOfficerId IS NULL AND Status = NEW` setting officer, `ASSIGNED`, `AssignedAt`, `UpdatedAt`.
- If 0 rows affected: `409` if the claim exists, `404` otherwise. This makes concurrent pickup race-safe: exactly one officer wins.
- Then adds `Claim picked up` activity and commits.

### 4.4 Assessment, reserve, approval and rejection

| Action | Endpoint → method | Rules and effects |
|---|---|---|
| Save assessment | `POST /claims/{id}/assess` → `AssessClaimAsync` | Officer (assigned) or manager. Blocked if `PENDING_INFORMATION` or already approved/rejected/settlement/paid/settled. Notes 5-4000; recommended amount 0..claimed. Inserts `ClaimAssessment` (Decision `Assessment`); status becomes `UNDER_ASSESSMENT` (or stays `PENDING_APPROVAL` if already there); activity recorded |
| Submit for approval | same, `submitForApproval: true` | Requires positive recommendation (new or latest existing). Assessment Decision `SubmittedForApproval`; activity `Assessment completed` → `Submitted for approval` (or `Assessment updated` if already pending); status `PENDING_APPROVAL` |
| Request information | `POST /claims/{id}/request-information` → `RequestInformationAsync` | Assigned officer only; allowed from ASSIGNED, UNDER_ASSESSMENT, CUSTOMER_RESPONDS, ASSESSED, PENDING_APPROVAL; message 5-2000; sets message/timestamp, clears previous customer response, status `PENDING_INFORMATION`; inserts assessment Decision `InfoRequested` |
| Update reserve | `POST /claims/{id}/reserve` → `UpdateReserveAsync` | Officer (assigned) or manager. Blocked when decided/terminal or `TotalPaid > 0`. Reserve 0..claimed, 2 decimals, must differ from current, reason 3-1000. Sets reserve, `Version++`, adds `ReserveHistory`, activity, outbox `ReserveChanged` |
| Approve | `POST /claims/{id}/approve` → `ApproveClaimAsync` | Status must be UNDER_ASSESSMENT/ASSESSED/PENDING_APPROVAL; requires latest positive recommendation; amount defaults to recommendation; ≤ claimed; 2 decimals. Officer: cannot exceed recommendation and cannot exceed `ApprovalLimitMyr` in MYR (`403`). Manager: capped at 1,000,000 MYR; override above recommendation requires notes. Sets `ApprovedAmount`, `EstimatedReserve = ApprovedAmount`, status `APPROVED`, `ApprovedAt`, `ApprovedByUserId`, `Version++`; assessment Decision `Approved`; activity; outbox `ClaimApproved` |
| Reject | `POST /claims/{id}/reject` → `RejectClaimAsync` | Officer (assigned) or manager; status in ASSIGNED/UNDER_ASSESSMENT/PENDING_INFORMATION/CUSTOMER_RESPONDS/ASSESSED/PENDING_APPROVAL; not allowed if `TotalPaid > 0`; reason 5-2000. Sets reserve and approved to 0, status `REJECTED`, `RejectedAt`, `RejectionReason`, `Version++`; assessment Decision `Rejected`; activity; outbox `ClaimRejected` |

### 4.5 Customer information-request loop

1. Officer calls `request-information` → status `PENDING_INFORMATION`, message stored on the claim, activity added.
2. Customer sees the request in `customer-claim-detail.component.ts` and submits `POST /claims/{id}/additional-information` → `ClaimService.RespondToInformationAsync`.
   - Ownership check (404 if not their claim); status must be `PENDING_INFORMATION`; message 2-4000.
   - Sets `CustomerResponseMessage`, `CustomerRespondedAt`, status `CUSTOMER_RESPONDS`; activity added. No outbox event (financials unchanged).
3. Officer's next assessment sees status `CUSTOMER_RESPONDS` and records `Assessment resumed` → `UNDER_ASSESSMENT`.

### 4.6 Settlement and payments

- `POST /claims/{id}/settlement` → `BeginSettlementAsync`: officer (assigned) or manager; only from `APPROVED`; status → `SETTLEMENT`; activity `Settlement initiated`. No version bump, no outbox event.
- `POST /claims/{id}/payments` → `RecordPaymentAsync`: **assigned officer only**.
  - Status must be `APPROVED`, `SETTLEMENT` or `PAID`. `remaining = EstimatedReserve - TotalPaid`; amount > 0, 2 decimals, ≤ remaining; payment reference 2-80 and globally unique (`409` on duplicate); method ≤ 60; notes ≤ 1000.
  - If first payment from `APPROVED`: adds `Settlement initiated` activity automatically.
  - `TotalPaid += amount`, `Version++`, adds `ClaimPayment` + `Payment recorded`/`Additional payment recorded` activity, status → `PAID`.
  - **Partial payment:** adds outbox `PaymentMade`, saves.
  - **Final payment (`newRemaining <= 0`):** opens an explicit transaction; adds `PaymentMade` with status override `PAID` at version N and saves; then sets status `SETTLED`, `SettledAt`, `Version++` (N+1), adds `Claim settled` activity and `ClaimSettled` outbox row, saves and commits. The two-save ordering guarantees the payment snapshot precedes the settlement snapshot in the outbox sequence.

### 4.7 Outbox → Kafka → Exposure Worker → manager exposure

1. **Business action** writes claim state + `outbox_events` row in one claims-DB transaction (`SaveChanges`). Kafka is never called inside that transaction.
2. **Publisher loop** (`OutboxPublisherHostedService.ExecuteAsync`): ensures topic exists once, then every second calls `PublishPendingAsync`.
3. **Publish batch:** selects due rows ordered by `Sequence` (max 25), deserializes `ClaimEventPayload`, calls `KafkaEventPublisher.PublishAsync(payload, payload.ClaimId.ToString())`, then sets `Attempts++`, `PublishedAt`, clears `LastError`, saves. On failure, backs off the current and remaining rows with `NextAttemptAt` and breaks.
4. **Kafka:** topic `claim-events`, one partition, messages keyed by claim ID (preserves per-claim ordering).
5. **Consumer loop** (`KafkaConsumerService`): manual commit; deserializes; rejects payloads with empty IDs; calls `ExposureProcessor.ProcessAsync`; on success commits the offset. `InvalidClaimEventException` → log, commit, discard. Other exceptions → log, wait 2 s, retry same message without committing.
6. **Projector** (`ExposureProcessor`): validates IDs, version > 0, non-empty status/market/type, non-negative amounts, supported currency; begins transaction; duplicate `EventId` → skip; `payload.Version <= existing.Version` → mark processed and skip; otherwise converts to MYR, upserts `exposures`, inserts `exposure_history` and `processed_events`, commits.
7. **Manager read:** `GET /api/v1/manager/exposure` → `ManagerController.Exposure` → `ExposureReadService.GetExposureAsync`: loads `exposures`, builds summary/by-market/by-type/by-status/by-claim (top 500). `GET /manager/exposure/history` builds a daily trend (latest snapshot per claim carried forward) plus a paged event log.

### 4.8 Manager dashboard and analytics

- `GET /api/v1/manager/dashboard` → `ManagerService.GetDashboardAsync`: loads all claims (with customer, policy, officer) into memory, computes counts, MYR totals, average processing days, status/market/type breakdowns, recent high-value claims, and pulls `OutstandingLiabilityExposureMyr` + `LastExposureUpdateAt` from the exposure projection.
- `GET /manager/workload` → per active officer: active/under-assessment/pending-info/pending-approval/overdue/high-value/closed counts and MYR reserve/paid/exposure totals.
- `GET /manager/performance?from=&to=` → per officer: handled, approved, rejected, settled, active, approval rate, average processing days, approved/paid MYR.
- `GET /manager/claims` → server-side filtered, paged register.
- Frontend pages: `manager-dashboard`, `manager-claims`, `manager-assignment`, `manager-workload`, `manager-performance`, `manager-exposure`, `manager-analytics`, `manager-exposure-history`.

---

## 5. Code Explanation (beginner-friendly)

### 5.1 `Program.cs` — the composition root

Think of `Program.cs` as the wiring diagram. It does five things in order:

1. **Reads and checks configuration** (lines 21-30): connection strings and JWT key must exist; the key must be at least 32 bytes or the app refuses to start.
2. **Registers services** (lines 32-51): `AddDbContext` tells EF Core how to connect; `AddScoped` means "one instance per HTTP request"; `AddSingleton` means "one instance for the whole app"; `AddHostedService` starts the outbox loop in the background.
3. **Configures authentication** (lines 53-86): validates JWT issuer, audience, signature, lifetime; converts 401/403 into the same problem-details format as other errors.
4. **Configures web behaviour** (lines 89-154): CORS allow-list, enum-as-string JSON, automatic 400 validation responses, Swagger with a Bearer button.
5. **Starts up** (lines 158-187): applies EF migrations, seeds demo data if enabled, installs middleware in the right order, maps controllers and `/health`, then `app.Run()`.

*Why the order of `Use...` matters:* authentication must run before authorization, and the exception middleware must wrap everything so it can catch failures from all later stages.

### 5.2 `ActorContext` — who is calling?

Every service method takes `ActorContext` instead of reading `HttpContext` directly. `ToActor()` reads JWT claims (`nameidentifier`, `role`, `customerId`, `officerId`, `name`, `email`) and produces a small immutable record. This keeps business logic testable and makes authorization explicit: a method can check `actor.Role` and `actor.CustomerId` without knowing anything about HTTP.

*Beginner concept — claim:* a claim is just a key/value fact inside a signed token. The server trusts it only because the token's signature was verified with the shared signing key.

### 5.3 `ClaimService` — the "validate → mutate → audit → outbox → save" pattern

Nearly every write method follows the same shape. `SubmitClaimAsync` (lines 123-215) is the clearest example:

```csharp
EnsureCustomerActor(actor);
var policy = await db.Policies.Include(p => p.Customer)
    .FirstOrDefaultAsync(p => p.Id == request.PolicyId && p.CustomerId == actor.CustomerId, ct);
// ... validation with throw new ApiException(400/404, "...") ...
var claim = new Claim { ... Status = ClaimStatus.NEW, Version = 1 };
db.Claims.Add(claim);
db.ClaimActivities.AddRange(/* SUBMITTED, NEW */);
db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ClaimSubmitted, now));
await db.SaveChangesAsync(ct);
return await GetCustomerClaimDetailInternalAsync(claim.Id, ct);
```

Key ideas:

- **EF Core change tracking:** entities loaded or added through `db` are tracked; `SaveChangesAsync` writes all pending changes in one implicit transaction.
- **`AsNoTracking()`** is used for read-only queries (faster, no change tracking). Methods that mutate use `LoadClaimForUpdateAsync` with tracking and `Include` for related collections, plus `AsSplitQuery()` to avoid a giant cartesian join.
- **`ApiException`** is the single way business code rejects a request; the middleware turns it into a consistent JSON error.
- **`Version`** is bumped only on financially meaningful transitions (reserve, approve, reject, payment, settle) and drives the exposure event ordering. Assignment, assessment, info requests and settlement start do not bump it.

### 5.4 Atomic pickup with `ExecuteUpdateAsync`

`PickupClaimAsync` (lines 471-503) shows how to avoid a classic race condition. Two officers clicking "pick up" at the same moment would both read `NEW` in a naive `if` check and both think they won. Instead the API runs one conditional SQL update:

```csharp
var affected = await db.Claims
    .Where(c => c.Id == claimId && c.AssignedOfficerId == null && c.Status == ClaimStatus.NEW)
    .ExecuteUpdateAsync(setters => setters
        .SetProperty(c => c.AssignedOfficerId, officerId)
        .SetProperty(c => c.Status, ClaimStatus.ASSIGNED)
        /* ... */);
if (affected == 0) { /* 409 if exists, else 404 */ }
```

The database decides the winner atomically; the loser sees 0 affected rows and gets `409 Conflict`.

### 5.5 Final payment — two saves in one transaction

`RecordPaymentAsync` (lines 955-1079) is the trickiest method. On the final payment it needs **two** outbox events with a guaranteed order: `PaymentMade` (status `PAID`, version N) before `ClaimSettled` (status `SETTLED`, version N+1). It opens a transaction, adds the first event and saves, then mutates to `SETTLED`, increments version, adds the second event and saves again, then commits:

```csharp
await using var transaction = await db.Database.BeginTransactionAsync(ct);
db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.PaymentMade, now, nameof(ClaimStatus.PAID)));
await db.SaveChangesAsync(ct);          // version N snapshot committed inside tx

claim.Status = ClaimStatus.SETTLED;
claim.SettledAt = now;
claim.Version++;                        // N+1
db.ClaimActivities.Add(/* PAID -> SETTLED */);
db.OutboxEvents.Add(OutboxFactory.Create(claim, ClaimEventTypes.ClaimSettled, now));
await db.SaveChangesAsync(ct);
await transaction.CommitAsync(ct);
```

Because `outbox_events.Sequence` is an identity column, insertion order becomes publication order.

### 5.6 Outbox publisher — at-least-once with backoff

`OutboxPublisher.PublishPendingAsync` (lines 23-75):

- Queries `PublishedAt == null && NextAttemptAt <= now`, ordered by `Sequence`, limited to `BatchSize`.
- Publishes each; **only after** `ProduceAsync` returns (broker acknowledgement) sets `PublishedAt` and saves.
- On exception, computes `delaySeconds = min(MaxRetryDelaySeconds, 2^min(attempts, 5))` and pushes `NextAttemptAt` for the failed row **and every row after it** (a broker outage affects them all), saves, and breaks out of the batch.
- The hosted service wraps this in a loop with `PollIntervalMs` delay and catches everything so a Kafka outage never crashes the API.

*Beginner concept — outbox pattern:* instead of doing "database write + message send" as two separate operations (where one can succeed and the other fail), you write the message into a database table in the same transaction as the business change. A separate worker reliably drains that table. This gives "at least once" delivery; consumers must therefore be idempotent.

### 5.7 `ExposureProcessor` — idempotent and order-tolerant

`ProcessAsync` (lines 20-153):

1. **Validate** the payload; invalid → `InvalidClaimEventException`, which the consumer logs and skips.
2. **Transaction** around all writes.
3. **Idempotency:** if `processed_events` already contains `EventId`, commit and return `false`. Duplicate deliveries (Kafka retries, publisher re-sends) do nothing.
4. **Ordering:** load `exposures` for the claim. If `payload.Version <= existing.Version`, record the event in `processed_events` and commit without applying it. A late, older snapshot cannot overwrite newer numbers.
5. **Apply:** convert each amount to MYR, upsert the `exposures` row (one row per claim, latest snapshot), append an `exposure_history` row (immutable log), insert `processed_events`, save, commit.

*Beginner concepts — Kafka:* a **topic** is an append-only log; a **partition** is an ordered slice of it (here there is one, so all messages are globally ordered); an **offset** is a consumer's position in the log; a **consumer group** shares the work and remembers committed offsets. Manual commit after the DB transaction is what prevents "offset advanced but data not written" on a crash.

### 5.8 Frontend essentials

- **Signals:** `signal(initial)` holds reactive state; `computed(() => ...)` derives values. `AuthService` stores the session in a signal and exposes `user = computed(...)`. Components use signals for loading/error/claim state instead of manually refreshing templates.
- **Reactive forms:** `FormBuilder.nonNullable.group({...})` with `Validators` gives typed form values, validation state and error messages. Used in login, submit claim and the claim workspace.
- **Guard:** `roleGuard(['CLAIMS_OFFICER'])` is a function returning a `CanActivateFn`. If there is no valid token it returns a `UrlTree` to `/login?returnUrl=...`; if the role is wrong it redirects to that user's own home.
- **Interceptor:** `authInterceptor` is a function that clones the request to add the `Authorization` header, then pipes the response through `catchError` to handle `401`.
- **Lazy loading:** `loadComponent: () => import(...)` and `loadChildren` mean each portal page is a separate JavaScript chunk fetched on demand.
- **Shared workspace:** `ClaimWorkspaceComponent` is reused by both `/officer/claims/:id` and `/manager/claims/:id`; it computes booleans like `canPickup`, `canAssess`, `canPay`, `canAssign` from the current user's role, assignment and status. These booleans only hide/disable UI — the API re-checks everything.

### 5.9 Glossary

| Term | Plain English |
|---|---|
| SPA | Single-page app: one HTML page whose JavaScript swaps views without full reloads |
| DTO | Data Transfer Object: the JSON shape a request/response uses, separate from database entities |
| Middleware | A function that wraps every HTTP request (logging, errors, auth) |
| DI | Dependency injection: classes declare what they need in their constructor; the framework supplies it |
| EF Core | Object-relational mapper: C# objects ↔ database rows |
| Migration | Versioned C# file that changes the database schema |
| `AsNoTracking` | Read without tracking changes (faster for queries you won't update) |
| Transaction | A group of database writes that all succeed or all roll back |
| Optimistic concurrency | Detect conflicting updates using a version/row token (`xmin` here) → `409` |
| Idempotent | Applying the same operation twice has the same effect as once |
| Outbox | Table of messages written in the same transaction as business data, drained later |
| Projection | A read-optimised copy of data built from events (here `chubb_exposure`) |
| FX | Foreign exchange; here converting local currency to MYR by `amount / rate` |
| JWT | Signed token carrying user identity and role claims |
| Guard / Interceptor | Angular functions that gate routes / modify HTTP requests |

---

## 6. Modification Guide

### 6.1 Where to change what

| I want to change... | Edit these files | Side effects / checks |
|---|---|---|
| Frontend API address | `frontend/src/app/core/api.config.ts` (`API_BASE`); if the origin changes, update `Cors:AllowedOrigins` in `Chubb.Claims.Api/appsettings.json` | Restart API after CORS change; check `scripts/start-apps.ps1` assumptions |
| Ports / connection strings | `Chubb.Claims.Api/appsettings.json`, `Chubb.Exposure.Worker/appsettings.json`, `frontend/src/app/core/api.config.ts`, `scripts/*.ps1`, `database/init-databases.sql` | Both API and Worker must point at the same exposure DB; tests default to 5433 (`CHUBB_TEST_ADMIN_CONN` override) |
| Branding, navigation labels, portal menu | `frontend/src/app/shared/shell.component.ts` (`NAV_BY_ROLE`), `styles.scss`, `index.html`, `login.component.ts` | Keep officer nav free of manager/exposure links; guards/routes are separate |
| Demo accounts / seeded data | `backend/src/Chubb.Claims.Api/Services/DbSeeder.cs` (+ `frontend/src/app/core/api.config.ts` demo buttons) | Seeder returns early if any user exists; reset databases to reseed (README §12). Seeded claim counts and outbox events are in the same file |
| Validation rules (amount, description, dates, files) | Backend: `ClaimService.cs` (authoritative). Frontend: matching component validators/hints. Tests: `ClaimSubmissionTests.cs`, `Sprint*` | Update both sides, but treat backend as the source of truth; add a test for the new rule |
| Claim status workflow | `Domain/Enums.cs` (`ClaimStatus`, `ClaimStatusRules`), `ClaimService.cs` guards, `ClaimMapper.cs` if DTO fields change, frontend `claim-workspace.component.ts` `can*` computed values + `format.ts` labels, tests | Changing/adding statuses affects dashboard counts, worker-agnostic projection, filters, overdue logic and UI labels. Do it in one small PR with tests |
| Approval limits | Officer limits: `ClaimsOfficer.ApprovalLimitMyr` (seeded in `DbSeeder.cs`, stored in DB); manager ceiling: `Authorization:ManagerApprovalLimitMyr` in `appsettings.json`; logic in `ClaimService.ApproveClaimAsync` | Changing seed values only affects fresh databases; existing DBs need a data update or reset |
| FX rates | `ExchangeRates` section in **both** `appsettings.json` files | API maps DTOs to MYR live; the Worker converts at projection time. Changing rates does not retroactively rewrite existing `exposures` rows until a new event for that claim is projected |
| Exposure formula (`reserve - paid`) | `Claim.OutstandingExposure` (`Domain/Entities.cs`), `OutboxFactory.Create`, `ExposureProcessor`, `ManagerService.ToRow` | Must stay consistent across claims DB, event snapshot and projection, or manager dashboard and exposure page will disagree. Add/adjust tests in `ExposureAndOutboxTests.cs` |
| Add a new outbox event type | `Chubb.Contracts/ClaimEventTypes.cs`; emit via `OutboxFactory.Create` in `ClaimService`; `ExposureProcessor` accepts any event type with valid payload (no switch on type) | Bump `claim.Version` when the event changes financial state; check `ExposureHistory` filters/UI labels; add outbox tests |
| Database schema (claims DB) | Entity in `Domain/Entities.cs` → mapping in `Data/ClaimsDbContext.cs` → run `dotnet ef migrations add <Name> --project src/Chubb.Claims.Api --startup-project src/Chubb.Claims.Api --output-dir Data/Migrations` | API auto-applies migrations at startup. Never edit an applied migration; add a new one. Seeder may need updating if new required columns |
| Database schema (exposure DB) | `Chubb.Exposure.Data/ExposureEntities.cs` + `ExposureDbContext.cs` + new migration in that project | Worker auto-applies at startup; API reads via `ExposureReadService` |
| Add a new API endpoint | DTO in `Dtos/`, action in a controller with `[Authorize]`, method in `ClaimService`/`ManagerService`, client method in `api.service.ts`, interface in `models.ts`, component usage | Decide role at controller **and** ownership at service; return problem-details via `ApiException`; add integration test |
| Add a filter to manager claims | `ManagerController.Claims` parameter → `ManagerService.GetClaimsAsync` → `frontend/src/app/features/manager/manager-claims.component.ts` | Keep pagination; index new high-selectivity columns if data grows |
| Document upload rules | `ClaimService.AllowedExtensions` / `UploadDocumentAsync`; `Storage:MaxFileSizeBytes` in appsettings; frontend accept/hint in claim workspace & customer detail | Storage path is `App_Data/uploads/<claimId>/`; no malware scanning exists |
| Change workflow permissions | `ClaimsController` role attributes + `ClaimService.Authorize*` helpers + frontend `can*` computed in `claim-workspace.component.ts` | Update `AuthAndRoleTests.cs` / `Sprint3AuthorizationTests.cs`; hiding UI is not security |
| Timeouts / batch sizes / polling | `Outbox` section in `Chubb.Claims.Api/appsettings.json`; consumer settings in `KafkaConsumerService.cs` | Smaller poll interval = more DB queries; larger batch = longer failure backoff |

### 6.2 A safe, controlled change recipe

1. **Write down the behaviour** you want and which layer owns it (UI, API rule, async projection, config).
2. **Find the smallest file set** using the table above.
3. **Make the backend change first**, including a failing/passing test in `Chubb.Claims.Tests` if it is a rule.
4. **Run the test suite** (requires local PostgreSQL on 5433): `cd backend && dotnet test Chubb.Claims.sln`.
5. **Update the frontend** to match (labels, validators, DTO fields in `models.ts`).
6. **Run the app** and exercise both the happy path and one error path.
7. **Commit small.** One behaviour per change makes AI-assisted or manual rollback trivial.

### 6.3 Changes that need a design discussion first

Do not silently change these; they cross component boundaries:

- The event payload shape (`ClaimEventPayload`) or event ordering/versioning rules.
- Splitting/merging databases, or letting the API write `chubb_exposure`.
- Removing the outbox and publishing directly to Kafka.
- Changing how `Version` is incremented, or the meaning of `EstimatedReserve`/`ApprovedAmount`.
- Adding a fourth role or changing JWT claim names.
- Replacing EF Core migrations with `EnsureCreated`, or editing existing migrations.
- Introducing a new external service (payments, storage, email).

### 6.4 Verified observations and gotchas (not changed — flagged for awareness)

1. **`PoliciesController` lives inside `CustomersController.cs`.** `docs/SYSTEM-ARCHITECTURE.md` lists it as a separate file under `Controllers/`; the class exists, just co-located. Not a functional issue.
2. **`SUBMITTED` is an activity state, not a stored claim status.** README's workflow shows `SUBMITTED → NEW`, but `SubmitClaimAsync` creates the claim directly as `NEW`; `SUBMITTED` appears only as the `FromStatus` of the first activity row (and in `AssignClaimAsync` as a tolerated previous status). Don't write code that expects to find claims in `SUBMITTED`.
3. **`BeginSettlementAsync` emits no outbox event and does not bump `Version`.** Financials don't change, so the projection is not updated; the exposure row's `Status` therefore stays `APPROVED` while the claim is `SETTLEMENT`, until the first payment event (`PaymentMade` with status `PAID`) is projected. If the exposure page must show `SETTLEMENT` immediately, that needs a deliberate event/version decision.
4. **`ClaimMapper.ToCustomerDetail` uses `DateTime.UtcNow`** for the policy status date (line 43), while the rest of the service uses injected `TimeProvider`. It is a minor consistency/testability smell, not a user-visible bug today.
5. **`UploadDocumentAsync` writes the file to disk before `SaveChangesAsync`.** If the DB save fails, an orphaned file remains in `App_Data/uploads/<claimId>/`. Low impact for the MVP; a cleanup-on-failure step would fix it.
6. **`GetQueueAsync` relies on the controller's role attribute** (`CLAIMS_OFFICER,CLAIMS_MANAGER`) rather than an in-service role check, unlike `GetAssignedAsync`. It's safe today because the controller enforces it; keep that in mind if the service is ever called from elsewhere.
7. **Manager dashboard mixes synchronous and asynchronous numbers.** Claim totals come from `chubb_claims`; `OutstandingLiabilityExposureMyr` and `LastExposureUpdateAt` come from the projection. A brief lag after a payment is expected. Also, because the dashboard calls `ExposureReadService`, the whole manager dashboard returns `503` if the exposure DB is down.
8. **`ManagerService.GetDashboardAsync` and `GetWorkloadAsync` load claims into memory**, and `ExposureReadService.BuildTrend` loads history before the window end into memory. Fine for 15 seeded claims; revisit before large data volumes.
9. **Seeded claims get one final-state outbox event each**, not a full event history. Exposure history for demo data therefore has one row per claim until you perform new actions.
10. **`docs/` is reliable but code wins.** The docs match the implementation closely; where they disagree (item 1-2), trust the source files.

---

## 7. Learning Plan

### 7.1 Concepts to learn, in priority order

| Tier | Concepts | Why this project needs them |
|---|---|---|
| 1. C# basics | classes, records, enums, nullable types, `async`/`await`, `Task`, LINQ (`Where`, `Select`, `Include`, `GroupBy`), `decimal`, generics | Every service and controller uses them |
| 2. ASP.NET Core | controllers, attribute routing, model binding, `[Authorize(Roles=...)]`, DI lifetimes, middleware pipeline, problem details, CORS, Swagger | `Program.cs` and `Controllers/` |
| 3. EF Core + PostgreSQL | `DbContext`, `DbSet`, `OnModelCreating`, migrations, tracking vs `AsNoTracking`, `SaveChanges`, transactions, unique indexes, `ExecuteUpdate`, `xmin` concurrency | `ClaimsDbContext`, `ClaimService`, `ExposureDbContext` |
| 4. Auth | password hashing, JWT structure/validation, claims → `ActorContext`, role vs ownership authorization | `AuthService`, `JwtTokenService`, `ActorContext` |
| 5. Messaging | topic/partition/offset/consumer group, producer acks, manual commit, at-least-once, idempotency, outbox pattern, backoff | `Outbox/`, `Chubb.Exposure.Worker` |
| 6. Angular | standalone components, signals/computed, reactive forms, DI with `inject()`, routing/lazy loading, guards, interceptors, `HttpClient`, RxJS `Observable`/`firstValueFrom` | `frontend/src/app` |
| 7. Testing | xUnit v3, `WebApplicationFactory`, test fixture per run, integration vs unit tests | `Chubb.Claims.Tests` |
| 8. Design vocabulary | layered/modular monolith, DTO mapping, service layer, CQRS-style read projection, eventual consistency, optimistic concurrency | Explaining and evolving the architecture |

### 7.2 Practical exercises on the real code

Do them in order; each is small and testable.

1. **Read-only trace (no edits).** Open `ClaimService.GetMyClaimsAsync` and `ClaimMapper.ToCustomerSummary`. List every field a customer receives. Then open `ClaimMapper.FillStaffSummary` and list the fields only staff receive. *Goal:* prove to yourself where exposure confidentiality is enforced.
2. **Add a filter (full stack, small).** Add an optional `currency` filter to `GET /api/v1/manager/claims`:
   - `ManagerController.Claims` (new query param) → `ManagerService.GetClaimsAsync` (apply `query.Where(c => c.Currency == normalized)`).
   - Add a test in `ClaimWorkflowTests.cs` or `Sprint*` asserting the filter narrows results.
   - Add the control in `manager-claims.component.ts` and pass it through `ApiService.getManagerClaims`.
   - *Acceptance:* existing 106 tests still pass; filtering by `SGD` returns only James Wong's seeded claim.
3. **Add a validation rule.** Reject claims whose `IncidentDate` is more than 10 years in the past. Implement in `ClaimService.SubmitClaimAsync` next to the existing date checks, mirror the hint in `customer-claim-new.component.ts`, and add a test in `ClaimSubmissionTests.cs`. *Observe:* the backend rule is what protects the data; the frontend is UX only.
4. **Write a missing edge-case test.** Pick one rule from §4.4/4.6 (e.g., manager cannot record a payment → expect `403`; duplicate payment reference → `409`; officer approving above limit → `403` with escalation text; overpayment → `400`). Copy the style in `ClaimWorkflowTests.cs` using the fixture's authenticated clients. *Acceptance:* test fails if you comment out the guard in `ClaimService`.
5. **Trace the outbox by hand.** Using a test or the running app, submit a claim and query `outbox_events` before and after the publisher runs. Then run `ExposureProcessor` twice with the same payload and confirm only one `exposure_history` row exists. *Goal:* see idempotency and version guards in action.
6. **Add an audit-only event (guided, then remove).** Add a new activity note in `ClaimService.BeginSettlementAsync` and verify it appears in the claim workspace timeline. Then ask: why is there no outbox event here? (See §6.4 item 3.) Write a short paragraph explaining the trade-off.
7. **Fix the `DateTime.UtcNow` inconsistency (small refactor).** Change `ClaimMapper.ToCustomerDetail` to accept a `DateOnly today` (or `TimeProvider`), update its call sites in `ClaimService`/`ClaimMapper`, run tests. *Goal:* practise a safe signature change across files.
8. **Frontend exercise.** Add a "Reset filters" button to `manager-claims.component.ts` that clears the filter form and reloads page 1. *Goal:* learn reactive forms + signals + `ApiService` query params without touching the backend.
9. **Write a one-page design note.** Explain how you would add a new `WITHDRAWN` claim status end-to-end. List every file from §6.1 you would touch, what each test should assert, and what happens to in-flight events. Do not implement it yet.

### 7.3 How to use an AI assistant safely on this codebase

- Ask for **explanations with file/line references** before asking for edits.
- Make the assistant **state which layer owns the change** and list side effects first.
- Keep changes **small and test-backed**; run `dotnet test` after each backend change.
- Never let an assistant invent endpoints, tables or statuses — ask it to read the file first.
- Review diffs for: migrations edited in place, authorization checks weakened, `Version`/outbox logic altered, customer DTOs leaking reserve/exposure fields.

---

## 8. Quick Reference

### 8.1 Endpoint → role → service

| Method & path (`/api/v1`) | Roles | Service method |
|---|---|---|
| `POST /auth/login` | anonymous | `AuthService.LoginAsync` |
| `GET /auth/me` | any authenticated | `AuthService.GetMeAsync` |
| `GET /customers/me` | CUSTOMER | `ClaimService.GetCustomerProfileAsync` |
| `GET /customers/me/dashboard` | CUSTOMER | `ClaimService.GetCustomerDashboardAsync` |
| `GET /policies/my?type=` | CUSTOMER | `ClaimService.GetMyPoliciesAsync` |
| `GET /claims/my` | CUSTOMER | `ClaimService.GetMyClaimsAsync` |
| `POST /claims` | CUSTOMER | `ClaimService.SubmitClaimAsync` |
| `GET /claims/queue` | OFFICER, MANAGER | `ClaimService.GetQueueAsync` |
| `GET /claims/assigned` | OFFICER | `ClaimService.GetAssignedAsync` |
| `GET /claims/officer/dashboard` | OFFICER | `ClaimService.GetOfficerDashboardAsync` |
| `GET /claims/{id}` | CUSTOMER, OFFICER, MANAGER | `ClaimService.GetClaimAsync` (role-shaped response) |
| `POST /claims/{id}/documents` | CUSTOMER, OFFICER, MANAGER | `ClaimService.UploadDocumentAsync` |
| `GET /claims/{id}/documents/{documentId}/download` | CUSTOMER, OFFICER, MANAGER | `ClaimService.DownloadDocumentAsync` |
| `POST /claims/{id}/additional-information` | CUSTOMER | `ClaimService.RespondToInformationAsync` |
| `POST /claims/{id}/pickup` | OFFICER | `ClaimService.PickupClaimAsync` |
| `POST /claims/{id}/assign` | MANAGER | `ClaimService.AssignClaimAsync` |
| `POST /claims/{id}/assess` | OFFICER, MANAGER | `ClaimService.AssessClaimAsync` |
| `POST /claims/{id}/request-information` | OFFICER (assigned) | `ClaimService.RequestInformationAsync` |
| `POST /claims/{id}/reserve` | OFFICER (assigned), MANAGER | `ClaimService.UpdateReserveAsync` |
| `POST /claims/{id}/approve` | OFFICER (assigned), MANAGER | `ClaimService.ApproveClaimAsync` |
| `POST /claims/{id}/reject` | OFFICER (assigned), MANAGER | `ClaimService.RejectClaimAsync` |
| `POST /claims/{id}/settlement` | OFFICER (assigned), MANAGER | `ClaimService.BeginSettlementAsync` |
| `POST /claims/{id}/payments` | OFFICER (assigned) | `ClaimService.RecordPaymentAsync` |
| `GET /manager/dashboard` | MANAGER | `ManagerService.GetDashboardAsync` |
| `GET /manager/workload` | MANAGER | `ManagerService.GetWorkloadAsync` |
| `GET /manager/performance` | MANAGER | `ManagerService.GetPerformanceAsync` |
| `GET /manager/claims` | MANAGER | `ManagerService.GetClaimsAsync` |
| `GET /manager/officers` | MANAGER | `ManagerService.GetOfficersAsync` |
| `GET /manager/exposure` | MANAGER | `ExposureReadService.GetExposureAsync` |
| `GET /manager/exposure/history` | MANAGER | `ExposureReadService.GetHistoryAsync` |
| `GET /health` | anonymous | inline lambda in `Program.cs` |

### 8.2 Commands

```powershell
# from repository root
.\scripts\setup-local-db.ps1      # local PostgreSQL cluster on 5433 + databases
.\scripts\start-kafka.ps1         # local Kafka KRaft on 9092
.\scripts\start-apps.ps1          # API :5080, Worker, Angular :4200 in separate windows

# manual
cd backend; dotnet run --project src/Chubb.Claims.Api
cd backend; dotnet run --project src/Chubb.Exposure.Worker
cd frontend; npm install; npm start

# tests (requires PostgreSQL on 5433 or CHUBB_TEST_ADMIN_CONN)
cd backend; dotnet test Chubb.Claims.sln

# new claims migration
cd backend
dotnet ef migrations add <Name> --project src/Chubb.Claims.Api --startup-project src/Chubb.Claims.Api --output-dir Data/Migrations
```

### 8.3 Claim status rules at a glance

- **Terminal:** `REJECTED`, `SETTLED` (everything else is "active").
- **Under assessment bucket:** `UNDER_ASSESSMENT`, `ASSESSED`, `CUSTOMER_RESPONDS`.
- **Overdue:** active claim older than 7 days (`ClaimStatusRules.OverdueAfterDays`).
- **High value:** claimed amount ≥ 25,000 MYR; **priority** CRITICAL ≥ 100,000 MYR, HIGH ≥ 25,000 MYR, else MEDIUM.
- **Financial snapshot:** `OutstandingExposure = max(0, EstimatedReserve - TotalPaid)`.

### 8.4 Files that must stay consistent when you change a DTO

When adding/changing a field on a claim response: `backend/.../Dtos/ClaimDtos.cs` (or `ManagerDtos.cs`) → `Services/ClaimMapper.cs` (or `ManagerService`/`ExposureReadService`) → `frontend/src/app/core/models.ts` → the component template(s) that display it. For request fields also update the matching `ApiService` method. For outbox payload fields update `Chubb.Contracts/ClaimEvents.cs` → `Services/OutboxFactory.cs` → `Chubb.Exposure.Worker/ExposureProcessor.cs` → `Chubb.Exposure.Data` entities → migration.
