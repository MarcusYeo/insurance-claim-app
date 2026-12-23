# Chubb APAC Claims Management MVP — System Architecture

**Version:** 1.0 · **Date:** 22 December 2026  
**Source of truth:** solution projects, `Program.cs`, controllers/services, Angular routes, outbox/worker code, EF Core migrations, scripts and `appsettings.json`.

This document describes the architecture that is actually implemented in the MVP. It does not include proposed components or features.

---

## 1. Solution Overview

| Project | Type | Responsibility |
|---|---|---|
| `Chubb.Claims.Api` | ASP.NET Core .NET 10 Web API | Modular monolith for identity, claims lifecycle, customer/officer/manager operations, outbox storage and exposure reads |
| `Chubb.Contracts` | .NET class library | Shared `ClaimEventPayload`, event type constants and FX `MoneyConverter` |
| `Chubb.Exposure.Worker` | .NET 10 `BackgroundService` host | Kafka consumer and idempotent exposure projection writer |
| `Chubb.Exposure.Data` | .NET class library | `ExposureDbContext`, projection entities and migrations |
| `Chubb.Claims.Tests` | xUnit v3 test project | API integration, financial, authorization, reliability, document and resilience tests |
| `frontend` | Angular 20 SPA | Three role-based portals consuming the REST API |

### 1.1 Technology stack

| Layer | Technology |
|---|---|
| Frontend | Angular 20 standalone components, Angular Material, RxJS signals, reactive forms, lazy-loaded routes |
| API | ASP.NET Core .NET 10, controllers, JWT bearer authentication, Fluent-style service layer, RFC 7807 problem details |
| Persistence | EF Core 10 + Npgsql, PostgreSQL 18 (workspace-local cluster on port 5433) |
| Messaging | Kafka 4.x KRaft on port 9092, Confluent.Kafka .NET client, topic `claim-events` |
| Documents | Local filesystem under `App_Data/uploads`, metadata in `chubb_claims.claim_documents` |
| Testing | xUnit v3 with Microsoft.Testing.Platform, `WebApplicationFactory<Program>`, Playwright Core browser scripts |
| Hosting | Local processes started by PowerShell scripts; no Docker configuration in the repository |
| API documentation | Swagger/OpenAPI v1 at `/swagger` |

### 1.2 Markets and reporting currency

Six APAC markets are represented through customer/policy market codes and configured currency rates: MYR, SGD, IDR, THB, PHP and VND. The reporting currency is **MYR**. Both API and Worker load the same `ExchangeRates` configuration and convert with `amount / rate`, rounded to 2 decimals away from zero.

---

## 2. High-Level System Architecture

```mermaid
flowchart LR
    CUSTOMER["Customer browser"] -->|"HTTPS REST"| ANGULAR["Angular SPA :4200"]
    OFFICER["Claims Officer browser"] -->|"HTTPS REST"| ANGULAR
    MANAGER["Claims Manager browser"] -->|"HTTPS REST"| ANGULAR
    ANGULAR -->|"JWT Bearer + /api/v1"| API["Claims API :5080"]
    API -->|"EF Core / Npgsql"| CLAIMS[("chubb_claims")]
    API -->|"Outbox publisher"| KAFKA[("Kafka claim-events :9092")]
    KAFKA -->|"Consumer group chubb-exposure-worker"| WORKER["Exposure Worker"]
    WORKER -->|"EF Core / Npgsql"| EXPOSURE[("chubb_exposure")]
    API -->|"Manager-only exposure reads"| EXPOSURE
    API -->|"Document bytes"| FILES[("App_Data/uploads")]
```

Key architectural properties:

- The API is the only writer of `chubb_claims`.
- The Exposure Worker is the only writer of `chubb_exposure`.
- The API reads `chubb_exposure` only for manager endpoints; claims APIs remain available if the projection database is down.
- Kafka is the integration boundary between claim state changes and liability exposure projection.
- Angular never calls the Worker or either database directly.

---

## 3. Angular SPA and Role-Based Portals

### 3.1 Shell and routing

`app.routes.ts` defines three guarded route trees:

| Route prefix | Guard | Portal |
|---|---|---|
| `/customer/**` | `roleGuard(['CUSTOMER'])` | Customer |
| `/officer/**` | `roleGuard(['CLAIMS_OFFICER'])` | Claims Officer |
| `/manager/**` | `roleGuard(['CLAIMS_MANAGER'])` | Claims Manager |
| `/login` | `guestGuard` | Shared sign-in |

`roleGuard` redirects unauthenticated users to `/login?returnUrl=...` and authenticated users in the wrong role to their own home route. `ShellComponent` renders navigation from `NAV_BY_ROLE`.

| Portal | Implemented pages |
|---|---|
| Customer | Dashboard, profile, policies, claims list, submit claim, claim detail |
| Claims Officer | Dashboard, incoming queue, assigned claims, shared claim workspace at `/officer/claims/:id` |
| Claims Manager | Dashboard, all claims, assignment, team workload, staff performance, liability exposure, analytics, exposure history, shared claim workspace at `/manager/claims/:id` |

The officer navigation array contains only **Dashboard**, **Incoming queue** and **My assigned claims**. There is no exposure link, no exposure route and no manager API call in the officer portal. Manager-only routes are also protected server-side by `[Authorize(Roles = "CLAIMS_MANAGER")]`.

### 3.2 Frontend data flow

- `AuthService` stores the JWT and decoded user; `auth.interceptor.ts` attaches `Authorization: Bearer <token>` to API requests.
- `ApiService` wraps REST calls against `API_BASE = http://localhost:5080/api/v1`.
- `ShellComponent` and feature components use Angular signals for reactive state.
- Charts are implemented as lightweight Angular components (`bar-chart`, `donut-chart`, `trend-chart`) rather than an external chart library.
- Document upload uses `multipart/form-data`; download uses a blob response.
- The Angular dev server is started with `npm start`; scripts assume port 4200.

---

## 4. ASP.NET Core Modular Backend

### 4.1 Internal modules

| Folder / project | Responsibility |
|---|---|
| `Controllers/` | HTTP surface: `AuthController`, `CustomersController`, `PoliciesController`, `ClaimsController`, `ManagerController` |
| `Services/` | `AuthService`, `ClaimService`, `ManagerService`, `ExposureReadService`, `ClaimMapper`, `OutboxFactory`, `DbSeeder` |
| `Domain/` | Entities, enums, status rules and computed `Claim.OutstandingExposure` |
| `Data/` | `ClaimsDbContext`, configurations, migrations and design-time factory |
| `Dtos/` | Request and response contracts |
| `Common/` | `ActorContext`, `PagedResult`, `Paging`, `ApiException`, exception middleware |
| `Auth/` | JWT options, token service, option classes |
| `Outbox/` | `OutboxPublisher`, `KafkaEventPublisher`, hosted publisher |

`ClaimService` owns all lifecycle decisions and ownership checks. `ManagerService` builds manager KPIs from `chubb_claims` plus the exposure projection. `ExposureReadService` reads only `chubb_exposure`.

### 4.2 Request pipeline

`Program.cs` configures, in order:

1. `ExceptionHandlingMiddleware` — maps `ApiException`, bad HTTP requests, concurrency conflicts, unique violations and unhandled exceptions to problem details.
2. CORS policy `AngularDev`.
3. Swagger and Swagger UI.
4. Authentication (JWT bearer).
5. Authorization.
6. Controller routing.
7. Anonymous `/health` endpoint.

At startup the API applies claims-database migrations and optionally seeds demo data. Controllers use `[Authorize]` / `[Authorize(Roles = ...)]`; service methods perform additional ownership and state validation.

### 4.3 Dependency injection and background work

| Registration | Lifetime |
|---|---|
| `ClaimsDbContext`, `ExposureDbContext` | Scoped |
| `ClaimService`, `ManagerService`, `AuthService`, `ExposureReadService`, `JwtTokenService`, `ExposureProcessor` (worker) | Scoped |
| `IEventPublisher` → `KafkaEventPublisher` | Singleton |
| `OutboxPublisher` | Singleton (creates scopes internally) |
| `OutboxPublisherHostedService`, worker `KafkaConsumerService` | Hosted background services |
| `TimeProvider.System`, `IPasswordHasher<User>` | Singleton |

---

## 5. Component Architecture

```mermaid
flowchart TB
    subgraph SPA["Angular 20 SPA"]
        AUTHUI["Login + AuthService + interceptor"]
        GUARD["RoleGuard + Shell navigation"]
        CUSTOMERUI["Customer components"]
        OFFICERUI["Officer components"]
        MANAGERUI["Manager components"]
        WORKSPACE["Shared claim workspace"]
        API_CLIENT["ApiService / models"]
    end

    subgraph APIAPP["Chubb.Claims.Api"]
        MW["ExceptionHandlingMiddleware"]
        CTRL["Controllers"]
        CLAIMSVC["ClaimService"]
        MGRSVC["ManagerService"]
        AUTHVC["AuthService + JwtTokenService"]
        READSVC["ExposureReadService"]
        OUTBOXSVC["OutboxPublisherHostedService"]
        MAPPER["ClaimMapper / OutboxFactory"]
        CTX["ClaimsDbContext"]
    end

    subgraph CONTRACTS["Chubb.Contracts"]
        EVENTS["ClaimEventPayload + event types"]
        FX["MoneyConverter / ExchangeRateOptions"]
    end

    subgraph WORKERAPP["Chubb.Exposure.Worker"]
        CONSUMER["KafkaConsumerService"]
        PROCESSOR["ExposureProcessor"]
        EXCTX["ExposureDbContext"]
    end

    subgraph INFRA["Infrastructure"]
        PG1[("chubb_claims")]
        PG2[("chubb_exposure")]
        KFK[("Kafka claim-events")]
        FILES[("App_Data/uploads")]
    end

    AUTHUI --> API_CLIENT
    GUARD --> CUSTOMERUI
    GUARD --> OFFICERUI
    GUARD --> MANAGERUI
    CUSTOMERUI --> WORKSPACE
    OFFICERUI --> WORKSPACE
    MANAGERUI --> WORKSPACE
    API_CLIENT -->|"JWT REST"| MW
    MW --> CTRL
    CTRL --> CLAIMSVC
    CTRL --> MGRSVC
    CTRL --> AUTHVC
    CTRL --> READSVC
    CLAIMSVC --> MAPPER
    CLAIMSVC --> CTX
    MGRSVC --> CTX
    MGRSVC --> READSVC
    AUTHVC --> CTX
    OUTBOXSVC --> CTX
    CTX --> PG1
    CLAIMSVC --> FILES
    MAPPER --> EVENTS
    OUTBOXSVC --> EVENTS
    OUTBOXSVC --> KFK
    KFK --> CONSUMER
    CONSUMER --> PROCESSOR
    PROCESSOR --> EVENTS
    PROCESSOR --> FX
    PROCESSOR --> EXCTX
    EXCTX --> PG2
    READSVC --> PG2
```

---

## 6. PostgreSQL Database Architecture

| Database | Writer | Reader | Purpose |
|---|---|---|---|
| `chubb_claims` | Claims API | Claims API | System of record: users, customers, officers, policies, claims, documents, assessments, payments, reserve history, activities, outbox |
| `chubb_exposure` | Exposure Worker | Claims API (manager endpoints only) | Read projection: latest exposure per claim, immutable event history, processed-event idempotency ledger |

Both databases live in the same local PostgreSQL 18 cluster on port 5433 but are intentionally separate. EF Core migrations are applied by the API (`claims`) and Worker (`exposure`) at startup. The full data dictionary is in `DATABASE-DESIGN.md`.

---

## 7. Claims Lifecycle Sequence

```mermaid
sequenceDiagram
    participant CU as Customer
    participant UI as Angular SPA
    participant API as Claims API
    participant DB as chubb_claims
    participant K as Kafka claim-events
    participant W as Exposure Worker
    participant ED as chubb_exposure
    participant MG as Manager portal

    CU->>UI: Submit claim and upload document
    UI->>API: POST /claims + POST /claims/{id}/documents
    API->>DB: Insert claim v1, activities, ClaimSubmitted outbox
    API-->>UI: 201 CustomerClaimDetailDto
    MG->>API: GET /manager/claims
    MG->>API: POST /claims/{id}/assign
    API->>DB: Update AssignedOfficerId and status ASSIGNED
    UI->>API: POST /claims/{id}/assess
    API->>DB: Insert assessment, status PENDING_APPROVAL
    UI->>API: POST /claims/{id}/reserve
    API->>DB: Version +1, reserve history, ReserveChanged outbox
    UI->>API: POST /claims/{id}/approve
    API->>DB: Version +1, status APPROVED, ClaimApproved outbox
    UI->>API: POST /claims/{id}/payments
    API->>DB: Payment row, PaymentMade then ClaimSettled outbox, status SETTLED
    DB-->>API: Outbox rows available
    API->>K: Publish ClaimSubmitted, ReserveChanged, ClaimApproved, PaymentMade, ClaimSettled
    K-->>W: Deliver snapshots keyed by ClaimId
    W->>ED: Upsert exposure, append history, mark processed
    MG->>API: GET /manager/exposure and /manager/exposure/history
    API->>ED: Read projection
    API-->>MG: Exposure and trend
    CU->>API: GET /claims/{id}
    API-->>CU: Customer detail with status SETTLED and payment reference
```

Status transitions are implemented in `ClaimService` and summarized in `API-DOCUMENTATION.md` §6. `REJECTED` and `SETTLED` are terminal.

---

## 8. Transactional Outbox and Kafka Workflow

```mermaid
flowchart TD
    A["ClaimService business action"] --> B["Begin claims DB transaction"]
    B --> C["Update claim and write audit rows"]
    C --> D["Insert OutboxEvent: JSON snapshot + event id + version"]
    D --> E["Commit claims DB transaction"]
    E --> F["OutboxPublisher polls PublishedAt is null and NextAttemptAt <= now"]
    F --> G["Publish ordered by Sequence, batch size 25"]
    G --> H["KafkaEventPublisher: key = ClaimId, Acks.All, idempotence enabled"]
    H --> I{"Broker acknowledged?"}
    I -- "yes" --> J["Set PublishedAt, increment Attempts, clear LastError"]
    I -- "no" --> K["Increment attempts, set LastError, push NextAttemptAt back exponentially up to 30s"]
    K --> F
    J --> F
    J --> L["Kafka topic claim-events, 1 partition, replication factor 1"]
```

Implemented event types: `ClaimSubmitted`, `ReserveChanged`, `ClaimApproved`, `ClaimRejected`, `PaymentMade`, `ClaimSettled`.

Each event payload is a self-contained financial snapshot: event ID, claim ID/number, version, market, claim type, status, currency, claimed amount, estimated reserve, approved amount, total paid, outstanding exposure and occurrence time. `OutstandingExposure` is computed as `max(0, EstimatedReserve - TotalPaid)` at event creation.

The final payment path uses an explicit transaction with two ordered saves so `PaymentMade` (status `PAID`, version N) is always committed before `ClaimSettled` (status `SETTLED`, version N+1).

---

## 9. Exposure Worker and Idempotent Processing

```mermaid
flowchart TD
    A["KafkaConsumerService polls claim-events"] --> B["Deserialize ClaimEventPayload"]
    B --> C{"Malformed JSON or missing IDs?"}
    C -- "yes" --> D["Log error and commit offset (discard)"]
    C -- "no" --> E["ExposureProcessor.ProcessAsync"]
    E --> F{"Payload valid? IDs, version > 0, status/market/type, non-negative amounts, supported currency"}
    F -- "no" --> G["InvalidClaimEventException: log and commit offset"]
    F -- "yes" --> H["Begin exposure DB transaction"]
    H --> I{"EventId already in processed_events?"}
    I -- "yes" --> J["Commit and skip duplicate"]
    I -- "no" --> K{"Existing projection version >= event version?"}
    K -- "yes" --> L["Mark processed, commit, ignore stale snapshot"]
    K -- "no" --> M["Convert amounts to MYR"]
    M --> N["Upsert exposures row"]
    N --> O["Append exposure_history row"]
    O --> P["Insert processed_events row"]
    P --> Q["Commit transaction"]
    Q --> R["Commit Kafka offset"]
    E --> S{"Transient failure?"}
    S -- "yes" --> T["Retry after 2s without committing offset"]
    T --> E
```

Consumer configuration:

- Group ID `chubb-exposure-worker`; `AutoOffsetReset = Earliest`; `EnableAutoCommit = false`; `EnableAutoOffsetStore = false`.
- Offsets are committed only after the projection transaction succeeds, or after a message is deliberately discarded.
- Duplicate `EventId` values and stale versions are recorded as processed but do not change the projection.
- Invalid payloads are logged and discarded; transient database failures are retried, so they do not block the partition.
- The Worker creates the topic if absent (1 partition, replication factor 1) and applies exposure-database migrations at startup.

---

## 10. Security and Data Flow

| Control | Implementation |
|---|---|
| Authentication | JWT bearer, HMAC-SHA256, issuer/audience/lifetime validation, 480-minute expiry, 30-second skew |
| Role authorization | Controller-level `[Authorize(Roles = ...)]` plus service-level role checks |
| Ownership | Customers see only their claims; officers see assigned claims or unassigned `NEW` queue claims; managers see all claims |
| Cross-tenant concealment | Other customers' claims return `404`; other officers' claims return `403` |
| Delegated authority | A positive assessment recommendation is required; officer approvals are capped by that recommendation and `ClaimsOfficer.ApprovalLimitMyr` in MYR. Managers may override with a justification, capped by `Authorization:ManagerApprovalLimitMyr` (default 1,000,000 MYR); overrides are written to assessment notes and activity timeline |
| Exposure confidentiality | All `/manager/**` routes require `CLAIMS_MANAGER`; officers have no exposure navigation and no manager API access |
| Concurrency | PostgreSQL `xmin` row version on `claims` plus atomic pickup update; conflicts become HTTP `409` |
| CORS | Only the two configured Angular origins |
| Password storage | ASP.NET Core Identity `PasswordHasher<User>`; login may rehash on success |
| Error disclosure | Problem details with trace ID; no stack traces returned |
| File containment | Uploaded file names are sanitized, stored under a claim-specific GUID folder with a generated GUID file name |

Data flow summary:

1. Customer/officer/manager actions reach the API with a JWT.
2. `ClaimService` validates role, ownership and status, then writes claim state and outbox rows in one `chubb_claims` transaction.
3. The outbox publisher moves committed snapshots to Kafka after broker acknowledgement.
4. The Worker applies snapshots idempotently to `chubb_exposure`.
5. Manager dashboards read the projection asynchronously; customer and officer views read the claims database synchronously.

---

## 11. Deployment Architecture

```mermaid
flowchart TB
    subgraph HOST["Local development host"]
        BROWSER["Chrome / Edge"]
        NG["Angular dev server :4200"]
        API["dotnet run Chubb.Claims.Api :5080"]
        WK["dotnet run Chubb.Exposure.Worker"]
        PG[("PostgreSQL 18 :5433")]
        KF[("Kafka 4.x KRaft :9092")]
        UP[("API App_Data/uploads")]
        OUT[("Kafka .local/kafka-data")]
        PGDATA[("PostgreSQL .local/pgdata")]
    end

    BROWSER --> NG
    NG --> API
    API --> PG
    API --> KF
    KF --> WK
    WK --> PG
    API --> UP
    PG --- PGDATA
    KF --- OUT
```

Startup scripts in `scripts/`:

| Script | Effect |
|---|---|
| `setup-local-db.ps1` | Creates the local PostgreSQL cluster/data directory and the two databases |
| `start-kafka.ps1` | Starts Kafka KRaft broker using `.local/kafka/server.properties` and `.local/kafka-data` |
| `start-apps.ps1` | Installs Angular dependencies if needed and starts API, Worker and Angular in separate PowerShell windows |

No container orchestration is configured; all components run as local processes. For production, the configuration explicitly needs secret replacement (JWT signing key, database credentials), replicated Kafka, managed PostgreSQL, secret storage and hardened document storage. These are hardening recommendations, not implemented MVP features.

---

## 12. Component Interactions and Failure Modes

| Scenario | Implemented behaviour |
|---|---|
| Kafka unavailable at startup | API still serves claims; outbox publisher logs and retries. Worker consumer loop retries every 3 seconds. |
| Publish acknowledgement lost | Outbox row remains unpublished and is republished; Worker deduplicates by `EventId`. |
| Worker restarts | Consumer starts from earliest offset, skips already-processed events and rebuilds only missing projections. |
| Projection DB unavailable | Manager exposure/history endpoints return `503`; other claims APIs remain available. |
| Concurrent claim edit | `xmin` row version conflict mapped to `409`; client must refresh. |
| Concurrent pickup | Atomic conditional update gives exactly one winner; others receive `409`. |
| Duplicate payment reference | Unique index plus service check produce `409`. |
| Invalid Kafka event | Logged and committed/discarded; transient failures continue retrying. |
| Out-of-order events | Lower/equal versions are marked processed but not applied to the projection. |

Detailed failure walkthroughs, recovery runbooks, residual risks and the matching test evidence are documented in [`RESILIENCE.md`](RESILIENCE.md).

---

## 13. Documentation Boundaries

The following are **not** implemented and are therefore not documented as architecture components: external payment gateway, email/SMS notification, malware scanning, object storage, Docker/Kubernetes deployment, API gateway, distributed tracing, dead-letter topic, and automated CI pipeline. They are recommendations for hardening, not present behaviour.
