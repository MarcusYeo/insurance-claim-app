# Architecture Rules and Enforcement

**Date:** 23 December 2026
**Purpose:** State the rules that keep this codebase maintainable, and make each rule enforceable rather than aspirational. Rules are grouped by layer, and every rule names how it is enforced: an automated test, an automated script, or a mandatory code-review check.

> **How to run the automated checks**
>
> ```powershell
> # Backend architecture tests (part of the normal xUnit suite; requires PostgreSQL on 5433)
> cd backend; dotnet test Chubb.Claims.sln --no-restore
>
> # Frontend import/session/HTTP boundary check
> cd frontend; npm run check:boundaries
> ```

---

## 1. The layering this project uses

### 1.1 Backend (one API project with folder layers, plus separate contracts/worker projects)

```text
Chubb.Contracts            (no project references)      shared event payload + FX converter
Chubb.Exposure.Data        (no project references)      exposure entities, DbContext, migrations
        ▲                              ▲
        │                              │
Chubb.Claims.Api  ──references──▶ Contracts, Exposure.Data
  Controllers  →  Services  →  Domain / Data / Dtos / Common / Outbox
  (HTTP only)     (rules)       (entities, EF mapping, contracts)

Chubb.Exposure.Worker ──references──▶ Contracts, Exposure.Data
  KafkaConsumerService → ExposureProcessor → ExposureDbContext
```

- The API and the Worker are separate processes; neither references the other.
- `Chubb.Contracts` and `Chubb.Exposure.Data` are shared leaves and must not depend on either host.
- Inside `Chubb.Claims.Api`, folders are the layers. `Controllers` call `Services`; `Services` use `Data` (EF Core) and `Domain`; `Dtos` are the only shapes that cross the HTTP boundary.

### 1.2 Frontend (Angular standalone app)

```text
src/app/
├─ core/       auth, HTTP client, guards, models, formatting   (no imports from shared/ or features/)
├─ shared/     shell, claim workspace, charts, metric card     (may import core/; never features/)
└─ features/   login, customer, officer, manager               (may import core/ and shared/; never another feature/)
```

---

## 2. Backend rules

| ID | Rule | Why it matters | Enforcement |
|---|---|---|---|
| **AR-B1** | Project dependencies point inward: `Chubb.Claims.Api` and `Chubb.Exposure.Worker` may reference `Chubb.Contracts` and `Chubb.Exposure.Data`; neither shared project may reference a host; the API and Worker must not reference each other | Prevents a cycle and keeps the shared contracts/entities usable by both processes | `ArchitectureRulesTests.Given_BackendProjects_When_InspectingAssemblyReferences_Then_DependenciesPointInward` + `.csproj` review |
| **AR-B2** | Controllers are transport-only: no `DbContext` injection, no EF Core queries, no business rules. Each action validates binding, calls one service method and returns its result | Keeps HTTP concerns separate from workflow rules so rules can be tested and reused | `ArchitectureRulesTests.Given_ApiControllers_When_InspectingDependencies_Then_NoControllerDependsDirectlyOnDbContext` + code review |
| **AR-B3** | All claim workflow and authorization logic lives in `ClaimService` (or domain helpers such as `ClaimStatusRules`); manager read models live in `ManagerService`; exposure reads live in `ExposureReadService` | One place to reason about state transitions, ownership and financial invariants | Code review; workflow tests in `ClaimWorkflowTests`, `Sprint1`–`Sprint3` |
| **AR-B4** | Domain entities stay persistence-ignorant: no EF Core attributes; mapping/indexes/precision are configured in `ClaimsDbContext` / `ExposureDbContext` | The domain model stays plain C# and testable; persistence choices do not leak into entities | `ArchitectureRulesTests.Given_DomainEntities_When_InspectingAttributes_Then_TheyStayFreeOfEfCoreAttributes` |
| **AR-B5** | Customer DTOs (`CustomerClaimSummaryDto`, `CustomerClaimDetailDto`) never contain reserve, outstanding exposure, reserve history or approver user ID fields. Customers receive the customer mapper; staff receive the staff mapper | Exposure confidentiality is a product rule, not a UI preference | `ArchitectureRulesTests.Given_CustomerClaimDtos_When_InspectingProperties_Then_NoReserveExposureOrApproverFieldsArePresent` + `Sprint5DocumentTests` customer JSON assertions |
| **AR-B6** | Every `/api/v1/manager/**` route requires `CLAIMS_MANAGER` at the controller level; manager endpoints never rely on the Angular navigation to hide them | Defense in depth: a customer or officer calling the API directly must receive `403` | `ArchitectureRulesTests.Given_ManagerController_When_InspectingAuthorization_Then_EveryManagerRouteRequiresClaimsManagerRole` + `AuthAndRoleTests` / `Sprint3AuthorizationTests` |
| **AR-B7** | Financial transitions write their `OutboxEvent` through `OutboxFactory.Create` in the **same** `SaveChangesAsync` (same database transaction) as the claim change. Kafka is only called by `OutboxPublisher` / `KafkaEventPublisher`, never inside a request handler | Guarantees the claim state and the event are consistent; a Kafka outage cannot fail a claim action | Code review of `ClaimService`; outbox tests in `ExposureAndOutboxTests` / `Sprint4ReliabilityTests` |
| **AR-B8** | Only the API writes `chubb_claims`; only the Exposure Worker writes `chubb_exposure`. The API reads `chubb_exposure` only through `ExposureReadService`. No cross-database transaction | Keeps a single writer per database and makes the asynchronous projection boundary explicit | Code review + project reference rule AR-B1 |
| **AR-B9** | Expected failures use `ApiException(status, detail)`; no stack traces or internal exception messages are returned to clients. Unexpected exceptions are logged with `traceId` and become a generic `500` problem-details response | Consistent API contract and safe error disclosure | Code review + `ExceptionHandlingMiddleware`; error assertions across the test suite |
| **AR-B10** | Time comes from the injected `TimeProvider` (`Now`, `Today`), not `DateTime.Now/UtcNow`; money uses `decimal` and `MoneyConverter` (never `double`/`float`); monetary inputs are rejected if they have more than two decimal places | Deterministic tests, correct rounding, consistent FX reporting | Code review; `Sprint2FinancialTests` sub-cent and FX reconciliation tests |
| **AR-B11** | Read queries use `AsNoTracking()`; detail queries that load many collections use `AsSplitQuery()`; updates load tracked entities through `LoadClaimForUpdateAsync`; concurrency conflicts are mapped to `409` | Predictable performance and explicit change tracking | Code review; `Sprint6ResilienceTests` concurrency tests |

### 2.1 Worker-specific rules

| ID | Rule | Enforcement |
|---|---|---|
| **AR-W1** | `ExposureProcessor` validates every payload before writing; invalid events throw `InvalidClaimEventException` and are discarded by the consumer, while transient errors retry without committing the offset | `Sprint4ReliabilityTests` invalid-payload test; code review |
| **AR-W2** | The projection write, `exposure_history` append and `processed_events` insert happen in one database transaction; the Kafka offset is committed only after that transaction commits | `ExposureProcessor` / `KafkaConsumerService` review; `Sprint4ReliabilityTests` |
| **AR-W3** | Idempotency is checked by `EventId` in `processed_events`; stale snapshots are rejected by `payload.Version <= existing.Version` | `ExposureAndOutboxTests`, `Sprint4ReliabilityTests` |
| **AR-W4** | The Worker never writes to `chubb_claims` and never calls the Claims API | Project reference rule AR-B1 + code review |

---

## 3. Frontend rules

| ID | Rule | Why it matters | Enforcement |
|---|---|---|---|
| **AR-F1** | `core/` must not import from `shared/` or `features/`; `shared/` must not import from `features/`; a feature must not import another feature; `features/` may import `core/` and `shared/` | Prevents circular dependencies and keeps the shared/auth core reusable | `frontend/scripts/check-boundaries.mjs` (`npm run check:boundaries`) |
| **AR-F2** | All HTTP calls go through `ApiService` (`core/api.service.ts`); components never inject `HttpClient` or call `fetch` directly | One place for URL construction, headers and typed DTOs | `check-boundaries.mjs` |
| **AR-F3** | Session storage (`localStorage`) is accessed only by `AuthService`; the token is attached by `authInterceptor` | Prevents inconsistent expiry checks and token leaks across components | `check-boundaries.mjs` |
| **AR-F4** | Route access is guarded by `roleGuard`; navigation is generated from `NAV_BY_ROLE`; the officer portal has no manager/exposure links or calls | UX-level protection only; the API remains the authority (AR-B6) | Code review + `AuthAndRoleTests` / browser walkthrough evidence in `BUSINESS_TESTING_REPORT.md` |
| **AR-F5** | Permission flags in `ClaimWorkspaceComponent` (`canAssess`, `canPay`, etc.) are convenience UI state; they must mirror, never replace, the service rules in `ClaimService` | Prevents the UI from offering actions the API will reject, and prevents hiding security-critical logic in the client | Code review; compare `claim-workspace.component.ts` computed flags with `ClaimService` guards |
| **AR-F6** | DTO interfaces in `core/models.ts` mirror the API DTOs; API calls are typed; error messages are extracted through `apiErrorMessage` | Keeps the client honest about the contract and gives consistent error UX | Code review + `ng build` type checking |

---

## 4. Enforcement layers

### 4.1 Automated (already in the repository)

| Check | Command | What it covers |
|---|---|---|
| Architecture tests | `dotnet test Chubb.Claims.sln --no-restore` (filter `FullyQualifiedName~ArchitectureRulesTests`) | AR-B1, AR-B2, AR-B4, AR-B5, AR-B6 |
| Behaviour regression tests | Same test command (106 tests before the architecture tests; 111 after adding them) | AR-B3, AR-B7, AR-B9, AR-B10, AR-B11, AR-W1–W3 |
| Frontend boundary check | `cd frontend; npm run check:boundaries` | AR-F1, AR-F2, AR-F3 |
| TypeScript compile | `cd frontend; npm run build` | AR-F6 (type errors fail the build) |
| .NET build | `dotnet build Chubb.Claims.sln --no-restore` | Nullable reference types and built-in .NET analyzers are enabled in the project files; warnings should be treated as review blockers |

### 4.2 Code review checklist (mandatory for every change)

Reviewers should be able to answer "yes" to all of these:

- [ ] Does every new controller action delegate to a service (no `DbContext` or EF LINQ in the controller)?
- [ ] Is every new workflow rule implemented in `ClaimService` (or a domain helper), with a matching test?
- [ ] Does every manager endpoint sit under `/api/v1/manager` and inherit `[Authorize(Roles = "CLAIMS_MANAGER")]`?
- [ ] Does any customer-facing DTO gain a reserve, exposure, reserve-history or approver field? (Must be no.)
- [ ] Does any financial transition forget the outbox row, the `Version` bump, or the activity record?
- [ ] Is the outbox row still written in the same `SaveChanges` as the claim change (no Kafka call in the request path)?
- [ ] Are customer/officer ownership checks still inside the service, not only in Angular?
- [ ] Are new frontend imports compliant with `core → shared → features` direction? (`npm run check:boundaries`)
- [ ] Are new HTTP calls made through `ApiService`?
- [ ] Do new tests follow the `Given_..._When_..._Then_...` naming pattern?
- [ ] If a migration is added, is it additive/expand-contract and does it have a rollback plan?
- [ ] Are secrets kept out of `appsettings*.json`, logs and tests? (Use environment variables or local user-secrets.)

### 4.3 Analyzers and CI (recommended next step)

- **Backend:** the SDK already enables .NET analyzers and nullable analysis. For stronger architectural enforcement, add `NetArchTest.Rules` or `ArchUnitNET` to the test project and express AR-B1/AR-B2/AR-B5/AR-B6 as fluent rules; alternatively keep the reflection-based `ArchitectureRulesTests` (zero extra dependencies) and run it in CI. Add `TreatWarningsAsErrors` in CI only after the baseline is clean.
- **Frontend:** add ESLint with `eslint-plugin-boundaries` or `eslint-plugin-import` (`no-restricted-paths`) to enforce AR-F1 at lint time; the Node script is intentionally dependency-free so it works before `npm install` tooling is configured.
- **CI gate:** run in this order — `dotnet build`, `dotnet test`, `npm ci`, `npm run check:boundaries`, `npm run build`. A PR should not merge if any step fails.
- **Exceptions:** any intentional violation must be documented in the PR description and, if permanent, recorded in this file with a date and reason. Do not silence a failing architecture test without an explicit decision.

---

## 5. Adding a feature — quick rule-of-thumb checklist

1. **Contract:** add/adjust DTOs in `Dtos/` and mirror them in `frontend/src/app/core/models.ts`.
2. **Rule:** put validation/authorization in `ClaimService` (or `ManagerService` for read models); keep the controller thin.
3. **Persistence:** change entities only if necessary, configure mapping in `ClaimsDbContext`, add a migration.
4. **Event:** if the change affects financial state, bump `Version` and add an outbox event through `OutboxFactory` in the same save.
5. **Exposure:** if the event changes what managers should see, confirm the Worker validation and projection fields.
6. **API:** add the controller action with the narrowest role attribute; add `ApiService` method; add UI.
7. **Tests:** add a `Given_When_Then` test for the happy path and at least one error path; run the architecture tests and boundary script.
8. **Docs:** update `API-DOCUMENTATION.md` and `SYSTEM-ARCHITECTURE.md` if the contract or flow changed.
