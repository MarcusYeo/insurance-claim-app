# AI Collaboration Journal — Chubb APAC Claims MVP

**Last updated:** 23 December 2026 (GMT+8)

This journal records how AI was used to build and improve this repository, which decisions were made, what was challenged, and how the generated code was reviewed.

**Primary sources.** The four build/testing/documentation rounds of 21–22 December 2026 are recorded from the actual prompt and response artifacts in `chubb_prompt/` (`chubb_prompt1.txt`–`chubb_prompt4.txt`, `chubb_response1.txt`–`chubb_response4.txt`). These files contain the exact requests and the AI's final replies, including the elapsed times reported by the AI. They do not contain intermediate reasoning or rejected drafts; where an alternative is described below as "considered", it is inferred from the decision visible in the final code/reply and is labelled accordingly. The architecture-review session of 22 December 17:13 and the reviewer-feedback update of 23 December are recorded from the active working session. Every "verified" result comes from a command or browser run reported in the artifacts or actually executed during the later sessions; gaps are labelled as gaps.

---

## 0. Prompt and response ledger

| Round | Prompt file (saved) | Request in one line | Response file | Elapsed time reported | Outcome |
|---:|---|---|---|---|---|
| 1 | `chubb_prompt1.txt` (21 Dec 23:44) | Build the complete Chubb APAC Claims MVP (Angular + ASP.NET Core + PostgreSQL + Kafka outbox + Exposure Worker + tests) | `chubb_response1.txt` | 47m 20s | MVP delivered; **47/47** tests, Angular production build, browser E2E, live services |
| 2 | `chubb_prompt2.txt` (22 Dec 00:06) | Seven-sprint business testing of the existing MVP (no redesign, no weakened rules) | `chubb_response2.txt` | 32m 50s | **101/101** tests (47 + 54 new), 6 defects fixed, 8 ambiguities documented, live Kafka pipeline verified |
| 3 | `chubb_prompt3.txt` (22 Dec 01:01) | Generate exactly three technical documents: API, system architecture, database design | `chubb_response3.txt` | 4m 52s | Three documents written and checked against 30 endpoints + `/health`, 11 claims tables, 3 projection tables |
| 4 | `chubb_prompt4.txt` (22 Dec 01:43) | Fix two user-found issues (MoneyConverter allocation; false approval-recommendation rule) and implement the business decision on approval authority | `chubb_response4.txt` | 18m 44s | Both fixed; **106/106** tests (101 + 1 + 4 new); A-05 resolved; browser E2E passed |
| 5 | Working session (22 Dec 17:13) | Act as senior architect/mentor; explain the project, no code changes | — | — | `docs/ARCHITECTURE-MAP.md` created; no application code changed |
| 6 | Working session (23 Dec 11:27) | Apply reviewer feedback (deployment decisions, worked API example, architecture rules, resilience doc, Given_When_Then tests, Docker Compose e2e, this journal) | — | — | Docs + 5 architecture tests + 1 Docker e2e test; **111/111** local, **112/112** with Docker Compose |

The original build was delivered in `C:/Development/insurance-claim-app`; the current workspace is `C:/Users/marcus.yeo/insurance-claim-app`.

---

## 1. Working rules set for the AI

### 1.1 From the initial build prompt (`chubb_prompt1.txt`)

- **MVP over architecture:** prioritise a functional end-to-end MVP over complex architecture or unnecessary features; build the backend first, then a functional frontend; time budget about one hour; no extensive boilerplate or unnecessary abstractions.
- **Stack:** Angular + TypeScript + Angular Material; C# ASP.NET Core Web API; PostgreSQL + EF Core; Apache Kafka; transactional outbox; JWT; xUnit v3; local installation **without Docker**.
- **Shape:** modular monolithic Claims API plus one lightweight .NET Exposure Worker; no microservices.
- **Security:** backend-enforced role-based authorization; all `/api/v1/manager/*` endpoints require `CLAIMS_MANAGER`; officers and customers get `403` on manager/exposure endpoints; hiding frontend elements is not a security measure.
- **Exposure:** the Worker maintains its own PostgreSQL database, not exposed directly to Angular; exposure is manager-only; officers may update reserves/payments for individual claims but never see consolidated exposure.
- **Workflow:** full lifecycle `SUBMITTED → NEW → ASSIGNED → UNDER_ASSESSMENT → … → SETTLED`; activity history with timestamps and responsible user.
- **Messaging:** outbox row written in the same transaction as the claim change; publish via a `BackgroundService`; mark published only after Kafka acknowledgement; retry failures; idempotent consumption; never publish Kafka inside the business transaction.
- **Data:** eleven entities (User, Customer, Policy, Claim, ClaimDocument, ClaimAssessment, ClaimsOfficer, ClaimPayment, ReserveHistory, OutboxEvent, Exposure), UUIDs, foreign keys, decimal money, indexes, seeded demo data for six markets and all three roles.
- **Delivery discipline:** start with the architecture diagram and project structure; implement incrementally; build and verify after each phase; actual working code, not pseudocode or mock-only screens; no hardcoded frontend business data.

### 1.2 From the business testing prompt (`chubb_prompt2.txt`)

- Test existing functionality first; do not rewrite working modules or introduce features.
- **Do not weaken existing validation or authorization to make tests pass.**
- Fix confirmed defects and add regression tests.
- **Do not invent insurance business rules; document ambiguities for business confirmation.**
- Preserve the existing architecture and technology stack.
- Run seven sprints in priority order; do not pass a critical failure without documenting it; deliver a report with scenarios, results, defects, coverage and risks; verify the Angular production build and the full workflow.

### 1.3 From the documentation prompt (`chubb_prompt3.txt`)

- Inspect the actual controllers, DTOs, services, EF entities, DbContext configuration and migrations before writing.
- Document only what is implemented; never invent endpoints, tables, columns, relationships or rules.
- Generate **exactly three** documents (`API-DOCUMENTATION.md`, `SYSTEM-ARCHITECTURE.md`, `DATABASE-DESIGN.md`) with Mermaid diagrams; no additional Markdown files; do not modify application code, schemas or behaviour.
- Verify endpoints against controllers, tables against migrations, and Mermaid diagrams; report gaps.

### 1.4 From the challenge prompt (`chubb_prompt4.txt`)

- Verify the report's claims against the real API before changing anything; provide reproducible evidence and the root-cause line in source.
- For the ambiguous approval rule, the human supplied the business decision: officers must follow the assessment recommendation; managers may override with justification up to a predefined maximum; all overrides are audited; amounts over the manager limit are blocked.

### 1.5 Ongoing rules used in later sessions

- Inspect before changing; never invent files or behaviour.
- Keep the backend as the authority; small, controlled edits; one behaviour per change.
- Do not report success without running it; mark unverified items.
- Ask before architectural changes; separate proposed production designs from implemented MVP behaviour.

---

## 2. Chronological log

### 2.1 Round 1 — Initial MVP build (21 December 2026 23:44; response 47m 20s; commit `bd93e97` "first")

**Request.** The full specification in `chubb_prompt1.txt`: three role portals in one Angular application, a modular ASP.NET Core API, PostgreSQL, transactional outbox to Kafka `claim-events`, an idempotent Exposure Worker with its own database, seeded data for six APAC markets, xUnit v3 tests including a mandatory role-permission matrix, local scripts and README, no Docker.

**Response outcome (`chubb_response1.txt`).**

- Delivered in `C:/Development/insurance-claim-app`: Angular on `:4200`, API on `:5080`, PostgreSQL on `:5433` (`chubb_claims`, `chubb_exposure`), Kafka on `:9092`, Worker consuming `claim-events`.
- Seeded state reported: **15 claims, 15 published outbox events, 15 exposure projections, MYR 336,515.70 outstanding liability exposure**.
- Verification reported: **47/47 xUnit v3 tests**, mandatory role matrix (401/403/404/200 cases), Angular production build with zero warnings/errors, browser walkthrough of all three portals with **0 console errors**, browser-driven E2E (customer submits claim + upload → officer pickup/assess/approve/settlement/payment → worker projects settled claim → customer sees final status, approved amount and payment reference), and customer responses confirmed to omit reserve/exposure fields.
- Explicitly no Docker or Docker Compose.

**Candidate decisions — kept, changed, challenged**

| Area | Options visible in the build | Decision | Why / follow-up |
|---|---|---|---|
| Backend project layout | Separate Domain/Application/Infrastructure/API projects vs one API project with folder layers | **Single API project with folder modules** (`Controllers`, `Services`, `Domain`, `Data`, `Dtos`, `Outbox`, `Common`, `Auth`) plus separate `Contracts`, `Exposure.Data`, `Exposure.Worker` | Prompt asked for a modular monolith and warned against unnecessary abstractions and boilerplate. Trade-off: boundaries are convention-based; this was later hardened by `ArchitectureRulesTests` and the frontend boundary script (23 Dec) |
| Database | SQL Server, PostgreSQL, in-memory | **PostgreSQL 18 + EF Core + Npgsql**, `xmin` used as the row-version concurrency token | Prompt required PostgreSQL; `xmin` avoids adding a row-version column |
| Messaging | Direct publish, in-process events, outbox + Kafka | **Transactional outbox + hosted publisher + Kafka + Worker** | Explicit prompt requirement; later resilience docs and tests cover broker outages, duplicates and stale versions |
| Workflow start state | Persist `SUBMITTED` then transition to `NEW` vs persist directly as `NEW` | **Persisted directly as `NEW`**; `SUBMITTED` recorded as the first `ClaimActivity` row | The prompt's diagram shows `SUBMITTED → NEW`; the implementation treats submission as an activity and queues the claim immediately. Flagged later in `ARCHITECTURE-MAP.md` §6.4 so nobody queries for stored `SUBMITTED` claims |
| Exposure formula | Prompt: `Current Reserve − Total Payments Made` | **`max(0, EstimatedReserve − TotalPaid)`** | The clamp prevents negative exposure; documented in `DATABASE-DESIGN.md` and `RESILIENCE.md` |
| Currency | Store local only, convert on display, convert in Worker | **Store original + MYR amounts** using `amount / rate` from configured rates; convert in API mappers and in the Worker | Prompt supplied fixed rates and MYR reporting; a later defect (D-03) fixed rounding order |
| Charts | External chart library vs hand-built SVG | **Hand-built Angular SVG components** (`bar-chart`, `donut-chart`, `trend-chart`) | Avoids an extra runtime dependency and CDN; satisfies the chart list in the prompt |
| Authentication | External identity provider vs local JWT issuer | **Local JWT issuer** (HMAC-SHA256, 480-minute tokens, PBKDF2 hashes, seeded demo credentials) | Self-contained local MVP; demo key and database password in `appsettings.json` were accepted only as demo values and flagged for production replacement (see `DEPLOYMENT-DECISIONS.md`) |
| Docker | — | **No Docker for local development** | Explicit prompt instruction ("Do NOT use Docker or Docker Compose"); preserved. On 23 Dec the reviewer requested a Docker Compose e2e test, which was added as an isolated test-only stack; local development remains Docker-free |

**Review of generated code and evidence.**

- The response reports the mandatory authorization matrix passing and a customer privacy check; source inspection confirms the enforcement points: `[Authorize(Roles = ...)]` on controllers, ownership checks in `ClaimService`, and separate customer/staff DTO mappers.
- Counts in the final source match the response: 15 seeded claims, 11 policies, 10 users, 15 seeded outbox events.
- Known demo limitations accepted at this stage: static JWT signing key, local filesystem document storage, single local Kafka broker, no refresh tokens/revocation, no dead-letter topic.

---

### 2.2 Round 2 — Business testing sprints (22 December 2026 00:06; response 32m 50s; commit `7127edb` "business test")

**Request.** `chubb_prompt2.txt`: seven testing sprints over the existing MVP — (1) lifecycle edge cases, (2) financial integrity and exposure reconciliation, (3) authorization and delegated authority, (4) outbox/Kafka/Worker reliability, (5) documents and customer experience, (6) concurrency and resilience, (7) end-to-end regression and acceptance — under the rules in §1.2.

**Response outcome (`chubb_response2.txt`).**

- **101/101 tests passed** (47 existing + 54 new regression tests across `Sprint1LifecycleTests.cs` … `Sprint6ResilienceTests.cs` and `TestSupport.cs`), Angular production build succeeded with no warnings/errors.
- Browser UI inspection (`verify-ui.mjs`): **0 console/page errors**; officer navigation limited to Dashboard, Incoming queue, My assigned claims (`OFFICER_HAS_EXPOSURE_LINK=false`).
- Browser E2E (`e2e-ui.mjs`): full lifecycle for claim `CLM-2026-ED794F2F` passed — submission + document upload → officer assignment/assessment/approval → settlement/payment → manager exposure/history → customer final status `Settled`.
- Live Kafka pipeline verified: four outbox events (v1–v4, sequences 16–19) published; `exposures` at version 4 `SETTLED` with reserve 6,500.00 / paid 6,500.00 / outstanding 0.00; `exposure_history` has four rows; 19 total `processed_events`.
- Eight rule ambiguities documented in `docs/BUSINESS_TESTING_REPORT.md` §7 (policy validity at submission, duplicate submissions, excess deduction, queue `status` filter, approval recommendation/override, manager payment recording, final-payment dual events, partial vs full settlement).
- Residual risks listed: single-node Kafka, no DLQ, no coverage metrics, E2E scripts not in CI, no load/soak testing, no payment/email integration, no virus scanning.

**Confirmed defects and fixes (all kept; no validation or authorization was relaxed)**

| ID | Defect | Root cause | Fix | Regression coverage |
|---|---|---|---|---|
| D-01 | Concurrent edits could silently overwrite each other | `Claim` had no optimistic concurrency token | PostgreSQL `xmin` as EF row version; `DbUpdateConcurrencyException` mapped to `409` problem details | Sprint 6 concurrent pickup/payment/approval/reserve tests |
| D-02 | Final payment could emit `ClaimSettled` before `PaymentMade` | Both outbox rows inserted in one `SaveChangesAsync`; insert order undefined | Explicit transaction with two ordered saves: `PaymentMade` (vN, `PAID`) then `ClaimSettled` (vN+1, `SETTLED`) | Sprint 4 ordering test; Sprint 2 settlement projection test |
| D-03 | Manager exposure totals could differ by one cent from the projection | Manager aggregation subtracted rounded MYR values instead of converting the local outstanding exposure | `ManagerService` converts `claim.OutstandingExposure` via `MoneyConverter.ToReporting`, matching `ClaimMapper` and the Worker | Sprint 2 FX reconciliation across DTO, projection, dashboard and market summary |
| D-04 | Paginated lists could duplicate or skip rows under concurrent inserts | Ordering used non-unique timestamps only | Deterministic `ClaimNumber` tie-breaker on all paged claim lists | Sprint 6 concurrent submission/pagination test |
| D-05 | Sub-cent amounts were silently rounded | Inputs were rounded without decimal-precision validation | Reject amounts with more than two decimals on submit, assess, reserve, approve and pay | Sprint 2 sub-cent rejection test |
| D-06 | Invalid Kafka events retried forever | Consumer treated all failures as transient | `InvalidClaimEventException` + payload validation; consumer logs, commits and discards poison events, keeps retrying transient failures | Sprint 4 invalid-payload test |

**Candidate decisions.**

- **Kept:** fix defects at the layer where they belong (concurrency in DbContext mapping, ordering in the service transaction, FX conversion in the manager aggregation, validation in the service), not by patching individual endpoints or weakening assertions.
- **Kept:** document business ambiguities instead of inventing rules; A-05 (whether the assessment recommendation constrains approval) was left open for a business decision — and later became the subject of Round 4.
- **Challenged by later evidence:** the response and report stated that "approval requires a valid recommended amount"; Round 4 proved this was a test artifact, not enforced behaviour.

**Review.** The response's verification is concrete (test counts, named browser scripts, event sequences, projection rows). Cross-checking the test report against source later showed the report's table of counts sums to 93 methods / 106 cases after Round 4; at Round 2 the suite was 101 cases (47 + 54). The report was updated after Round 4.

---

### 2.3 Round 3 — Three technical documents (22 December 2026 01:01; response 4m 52s; commit `a112625` "docs and fix")

**Request.** `chubb_prompt3.txt`: inspect the actual implementation and generate exactly three documents — `docs/API-DOCUMENTATION.md` (overview, JWT/role authorization, permissions, endpoints, request/response examples, status codes, pagination/filtering, lifecycle), `docs/SYSTEM-ARCHITECTURE.md` (stack, Angular portals, backend, databases, outbox, Kafka, Worker, security, deployment, Mermaid diagrams) and `docs/DATABASE-DESIGN.md` (both databases, every table/column/type, keys, indexes, ER diagrams, lifecycle and projection processing). No other Markdown files; no application/schema changes; verify against controllers and migrations.

**Response outcome (`chubb_response3.txt`).** Elapsed 4m 52s. The AI reported inspecting the implementation first, finding **30 controller endpoints plus `/health`**, **11 domain tables** in `chubb_claims` and **3 projection tables** in `chubb_exposure`, writing the three documents, then verifying endpoints, database columns and Mermaid syntax against the implementation. The final reply is brief (429 bytes); the deliverables are the three documents themselves.

**Candidate decisions.**

- **Kept:** documentation-only scope; no code or schema changes; exactly three documents in that round. Additional documents (`ARCHITECTURE-RULES.md`, `DEPLOYMENT-DECISIONS.md`, `RESILIENCE.md`, `ARCHITECTURE-MAP.md`) were added only later in response to separate requests/reviewer feedback, not during this round.
- **Kept:** diagrams as Mermaid in Markdown so they are reviewable and version-controlled with the text.
- **Note:** the system-architecture document lists `PoliciesController` under `Controllers/`; in source it is a second class inside `CustomersController.cs`. This is a file-layout inaccuracy, not a missing endpoint; recorded in `ARCHITECTURE-MAP.md` §6.4.

**Review.** Endpoint inventory, role attributes and table counts were cross-checked against the controllers, `ClaimsDbContext` and both migration files. The docs are written from the implemented code, not from the prompt's wish list; for example, they explicitly record that `SUBMITTED` is an activity state and claims are stored as `NEW`.

---

### 2.4 Round 4 — User-found defects and approval authority decision (22 December 2026 01:43; response 18m 44s)

**Request.** `chubb_prompt4.txt` is an evidence-based challenge with two findings:

1. `MoneyConverter.GetRate()` unnecessarily creates a new dictionary on every call.
2. The testing report's claim *"Approval requires a completed assessment with a valid recommended amount"* is **false**. The user wrote two temporary xUnit tests against the real API, ran them, and both passed (then deleted the file):
   - Pick up a claim → save an assessment with no recommendation (`submitForApproval: false`) → approve with `approvedAmount: 9000` → **200**, approved at 9,000.
   - Assess a 20,000 claim with a recommendation of 1,000 → approve with `approvedAmount: 20,000` → **200**, approved at 20,000 — 20× the recommendation.
   - Root cause identified in `ClaimService.cs:782-784`: `var approvedAmount = request.ApprovedAmount ?? latestRecommendation ?? claim.EstimatedReserve;` — a supplied amount wins unconditionally; `ApproveClaimAsync` only gated on status and `ClaimedAmount`. The existing test (`Sprint1LifecycleTests.cs:75`) only checked failure from `ASSIGNED` and then approved using the recommendation, never an explicit amount that bypassed it.
3. The user supplied the business decision: **officers must follow the assessment recommendation and cannot approve above it; managers may override with valid justification up to a predefined maximum approval limit; all overrides must be recorded for audit; amounts exceeding the manager's limit must be blocked.**

**Response outcome (`chubb_response4.txt`).** Elapsed 18m 44s.

- **MoneyConverter:** `GetRate()` now performs a case-insensitive lookup directly over configured keys using `ReadOnlySpan<char>` — zero additional allocations. Added regression test `MoneyConverter_GetRate_Uses_CaseInsensitive_Lookup_Without_Copying_Rates` (mixed-case input, whitespace, unknown currency, non-positive rate).
- **Approval authority (A-05) implemented:**
  - positive assessment recommendation required, otherwise `400`;
  - officers cannot approve above the recommendation (`403`) and remain bounded by `ClaimsOfficer.ApprovalLimitMyr` in MYR;
  - managers may override only with a non-empty `notes` justification (`400` otherwise);
  - manager approvals capped by `Authorization:ManagerApprovalLimitMyr` (default **1,000,000 MYR**), exceeding it returns `403`;
  - override audit (recommendation, approved amount, justification) written to existing `claim_assessments.AssessmentNotes` and `claim_activities.Notes` — **no schema change**;
  - four new regression tests: approval without recommendation, officer above recommendation, manager override justification/audit, manager above ceiling.
- **Documentation corrected:** the false statement was fixed; A-05 marked resolved; `docs/BUSINESS_TESTING_REPORT.md` §11 change log added.
- **Verification reported:** **106/106 tests passed** (101 + 1 MoneyConverter + 4 approval); browser E2E full workflow passed with `ERROR_COUNT=0`; the E2E scripts were also fixed to generate a unique payment reference per run instead of a hardcoded one.
- **Key modified files:** `Chubb.Contracts/ExchangeRates.cs`, `Services/ClaimService.cs`, `Auth/Options.cs`, `Program.cs`, `appsettings.json`, `ExposureAndOutboxTests.cs`, `Sprint1LifecycleTests.cs`, API/architecture/testing docs, `README.md`, `.local/pw/e2e-ui.mjs`.

**Candidate decisions — kept, changed, challenged**

| Finding / decision | Outcome | Reason |
|---|---|---|
| MoneyConverter allocation | **Fixed** with `ReadOnlySpan<char>` lookup + regression test | Unambiguous performance defect; no behaviour change |
| Report claim "approval requires a valid recommended amount" | **Challenged and corrected** | The user's temporary tests proved the rule was not enforced; the existing test had a coverage hole |
| Approval rule | **Changed** to officer-bound recommendation, audited manager override, manager ceiling | Business decision supplied by the human; closes the delegated-authority bypass where a 50k-limit officer could approve a 50k claim recommended at 1k |
| Audit storage | **No schema change**; reuse existing assessment/activity notes | Existing columns carry the audit detail; avoids a migration |
| E2E payment reference | **Fixed** in `.local/pw/e2e-ui.mjs` to be unique per run | Hardcoded reference caused repeat-run failures |
| Any weakening of existing validation or authorization | **Rejected** | Prompt 2 rule; the fix tightened controls instead |

**Review / lesson.** This round is the clearest example of why report claims must be checked against running code. The earlier AI-generated test validated only the path it was written for, and the documentation repeated the assumption as a rule. The human's two throwaway tests falsified it in minutes. The fix was made in the service layer, covered by four regression tests, and the documentation was corrected rather than left inconsistent. Final suite after this round: **106/106**.

---

### 2.5 Architecture review and mentor map — 22 December 2026 17:13 (working session)

**Request.** Act as a senior software architect and mentor: inspect the project, explain what it does, map architecture/source/feature flows, explain key code in beginner-friendly language, provide a modification guide and learning plan; do not rewrite or modify code; never invent files or architecture.

**What was done.** Read the backend (Program, domain, DbContext, controllers, services, outbox, Worker, contracts, tests) and frontend (routes, guards, interceptor, `ApiService`, `AuthService`, shell, workspace, representative feature components). Created `docs/ARCHITECTURE-MAP.md` and an inline architecture diagram. **No application code was changed.** Verified from source: 106 test cases (93 `[Fact]` + 13 `[InlineData]`), 15 seeded claims, 11 seeded policies.

**Findings documented rather than changed**

| Observation | Decision |
|---|---|
| `PoliciesController` lives inside `CustomersController.cs` (docs list it as a separate file) | Documented; no code move |
| Claims are stored as `NEW`; `SUBMITTED` is only an activity row | Documented; warned against querying for stored `SUBMITTED` claims |
| `BeginSettlementAsync` does not bump `Version` or emit an outbox event, so the exposure row's status stays `APPROVED` until the first payment event | Flagged as a product decision; not changed |
| `ClaimMapper.ToCustomerDetail` uses `DateTime.UtcNow` instead of the injected `TimeProvider` | Flagged as a minor testability inconsistency; left unchanged |
| `UploadDocumentAsync` writes the file before `SaveChangesAsync`, leaving an orphan file if the DB save fails | Flagged as low-impact MVP risk; not changed |

---

### 2.6 Reviewer feedback update — 23 December 2026 11:27 (working session)

**Request.** Apply reviewer feedback: (1) deployment decision doc with JWT rotation, managed database and secret storage trade-offs; (2) one worked endpoint example in `API-DOCUMENTATION.md` with schemas, errors, curl/Postman; (3) architecture rules doc with enforcement; (4) tests named `Given_When_Then` and one Docker Compose Postgres + Kafka e2e integration test; (5) failure-scenario documentation in `SYSTEM-ARCHITECTURE.md` or a new `RESILIENCE.md`; (6) `AI_JOURNAL.md`; (7) keep functional completeness as is.

**What was delivered**

- `docs/DEPLOYMENT-DECISIONS.md`: JWT key ring with `kid` + overlap runbook (vs static key, asymmetric JWKS, external IdP); managed PostgreSQL choice (Azure Flexible Server primary, AWS RDS equivalent, self-managed rejected) with two-instance layout; cloud secret manager + workload identity (vs config/env, Kubernetes Secrets, Vault); topology/rollout. Clearly marked as proposed, not implemented.
- `docs/API-DOCUMENTATION.md` §5.6: worked `POST /api/v1/claims/{id}/approve` example — request/response schema, example response, 15-case error table, curl, PowerShell and importable Postman collection.
- `docs/ARCHITECTURE-RULES.md` + enforcement: `backend/tests/Chubb.Claims.Tests/ArchitectureRulesTests.cs` (5 reflection tests: controllers do not inject DbContext, manager controller requires `CLAIMS_MANAGER`, customer DTOs carry no reserve/exposure/approver fields, domain entities have no EF attributes, project dependency direction) and `frontend/scripts/check-boundaries.mjs` (`npm run check:boundaries`: core/shared/features import rules, HTTP and `localStorage` access).
- `docs/RESILIENCE.md`: Kafka down (publish/consume), duplicate delivery, stale/out-of-order versions, poison payloads, projection DB outage, concurrency — with code walkthroughs, recovery runbook, residual risks and test evidence; linked from `SYSTEM-ARCHITECTURE.md` §12.
- Tests: all **96 test methods renamed** to `Given_..._When_..._Then_...`; `DockerComposeE2ETests.cs` (opt-in, skips unless `CHUBB_E2E_BASE_URL` is set); `docker-compose.e2e.yml` (isolated Postgres 18 + Kafka 4.1 on ports 55433/59092); `scripts/run-e2e-docker.ps1` (builds, starts stack + API on 5081 + Worker, runs the full suite, tears down).
- `AI_JOURNAL.md` (this file), `README.md` documentation index and updated test commands, `docs/BUSINESS_TESTING_REPORT.md` §11.3.

**Problems found and fixed while implementing (review of my own generated code)**

1. Architecture test compile errors / analyzer warnings (`Assert.DoesNotContain` method-group overload; xUnit2012 warning) → rewrote with typed lambdas; build now 0 warnings, 0 errors.
2. `dotnet test <project>` from repo root failed under .NET 10 with *"Testing with VSTest target is no longer supported by Microsoft.Testing.Platform"* because `backend/global.json` was not in the working directory → script runs `dotnet test Chubb.Claims.sln` from `backend/`.
3. `ASPNETCORE_URLS=http://127.0.0.1:5081` was ignored because `appsettings.json` has `"Urls": "http://localhost:5080"` → script sets the `Urls` environment variable instead.
4. PowerShell 5.1 `Start-Process` threw *"Item has already been added. Key in dictionary: 'HTTPS_PROXY'"* due to duplicate upper/lower-case proxy env vars in the sandbox → conditional cleanup at the top of the script.
5. `docker compose down` progress on stderr masked the real failure under `$ErrorActionPreference='Stop'` → explicit catch message and silenced teardown.
6. Test output noise → full `dotnet test` output written to `.local/e2e/test.log`, only the tail printed.

**Verification on 23 December**

| Check | Result |
|---|---|
| `dotnet build backend/Chubb.Claims.sln --no-restore` | Build succeeded, **0 warnings, 0 errors** |
| Local suite before the rename (PostgreSQL 5433) | **106/106 passed** |
| Local suite after rename + 5 architecture tests | **111/111 passed** |
| `node frontend/scripts/check-boundaries.mjs` | Passed |
| `scripts/run-e2e-docker.ps1` (Postgres 18 + Kafka 4.1 + real API/Worker + full suite) | **112/112 passed, 0 failed, 0 skipped** — includes the new Docker Compose lifecycle test |
| Postman JSON in API docs / `frontend/package.json` | Valid |

**Not verified / not changed.** Production deployment items (key ring, managed databases, secret manager) are proposed designs only. Angular application code was not modified, so the Angular build and browser walkthrough were not re-run this round; the 22 December results stand. Docker is required only for the e2e script; local development stays Docker-free.

---

## 3. Decisions: what I kept, challenged and rejected

| Area | Proposal / claim | Outcome | Reason |
|---|---|---|---|
| Stack and shape | Angular Material + ASP.NET Core + PostgreSQL/EF + Kafka + outbox + JWT + xUnit v3; modular monolith + one Worker | **Kept** | Explicit requirements in `chubb_prompt1.txt` |
| No Docker | Local-only development | **Kept for local dev; changed for tests on 23 Dec** | Prompt 1 forbade Docker; reviewer later asked for a Docker Compose e2e, so an isolated test-only stack was added and the opt-in test skips when unset |
| Single API project with folders | vs separate Domain/Application/Infrastructure projects | **Kept** | Prompt 1 warned against unnecessary abstractions; boundaries later enforced by `ArchitectureRulesTests` and `check-boundaries.mjs` |
| Workflow `SUBMITTED → NEW` | Persist `NEW` directly, record `SUBMITTED` as activity | **Kept, documented** | Avoids an unreachable stored state; documented as a known deviation from the prompt diagram |
| Exposure formula | Prompt `reserve − paid` | **Kept with `max(0, …)` clamp** | Prevents negative exposure; covered by tests |
| `xmin` concurrency token | vs explicit row-version column | **Kept** | Native PostgreSQL; no schema column; fixed D-01 |
| Final-payment event ordering | Single save vs two ordered saves in a transaction | **Kept two saves** | Deterministic `PaymentMade` vN then `ClaimSettled` vN+1 (D-02) |
| FX reconciliation | Subtract rounded MYR values vs convert local outstanding exposure | **Kept direct conversion** | Fixes one-cent discrepancy (D-03) |
| Approval rule | "Approval requires a valid recommended amount" | **Rejected after user challenge; corrected** | User's temporary tests proved the rule was not enforced; implemented officer-bound/manager-override/ceiling rules with 4 regression tests and corrected docs (Round 4, A-05) |
| Approval audit storage | New columns vs existing notes columns | **Kept existing columns** | No schema change; audit detail fits `AssessmentNotes` / `claim_activities.Notes` |
| Business ambiguities | Guess rules vs document for confirmation | **Documented, not invented** | Prompt 2 rule; A-05 later resolved by the human; other seven remain in the report §7 |
| Exactly three docs | Additional Markdown in the same round | **Rejected during Round 3** | Prompt 3 required exactly three files and no code changes; extra docs were added only in later rounds when requested |
| `MoneyConverter.GetRate` allocation | Copy dictionary per call | **Challenged and fixed** | Replaced with `ReadOnlySpan<char>` scan + regression test (Round 4) |
| Test naming | Leave existing names | **Changed** | All 96 test methods renamed to `Given_When_Then` on 23 Dec |
| Architecture enforcement | Docs only vs tests/analyzers | **Tests + dependency-free script chosen** | Reflection tests and a Node script; NetArchTest/ESLint boundary plugins deferred and noted in `ARCHITECTURE-RULES.md` |
| Production deployment | Implement key ring / managed DB / secret manager now | **Documented as proposals, not implemented** | Out of MVP scope; would change runtime behaviour and require infrastructure |

---

## 4. How I review generated code

- **Do not trust a report claim; run the code.** The most important example is Round 4: the report and a passing test both said approval required a valid recommendation, but two temporary tests against the live API proved otherwise. The user challenged it with reproducible evidence and a root-cause line; the fix was implemented and the documentation corrected.
- **Check the test actually covers the rule.** The earlier test only checked approval failure from `ASSIGNED` and then approved using the recommendation; it never tried an explicit amount that bypassed the recommendation. New regression tests now cover each branch (no recommendation, officer above recommendation, manager override with/without justification, manager above ceiling).
- **Fix at the right layer.** Concurrency in `ClaimsDbContext`, ordering in `ClaimService`'s transaction, FX conversion in `ManagerService`, idempotency in `ExposureProcessor`, authorization in `ClaimService` and controller attributes.
- **Read the source before documenting.** `ARCHITECTURE-MAP.md` and the Round 3 documents were produced from controllers, DTOs, DbContext and migrations; discrepancies found (e.g., `PoliciesController` file location, `SUBMITTED` not stored) were recorded rather than hidden.
- **Verify security on negative paths.** Role matrix tests assert `401`/`403`/`404`; customer JSON assertions confirm reserve/exposure fields are absent; the officer navigation check confirms no exposure link and `OFFICER_HAS_EXPOSURE_LINK=false`.
- **Run the builds and the full suite.** Counts in this journal are from actual runs: 47 → 101 → 106 → 111 → 112 across the rounds; failures encountered during the 23 December update were fixed and recorded in §2.6.
- **State what was not done.** Production infrastructure, load/soak testing, malware scanning, DLQ, CI integration and browser re-run on 23 December are explicitly listed as not verified.

---

## 5. Verification ledger

| Date | Evidence | Result |
|---|---|---|
| 21–22 Dec (Round 1, `chubb_response1.txt`) | xUnit v3; role matrix; Angular production build; browser walkthrough; browser E2E; customer privacy check | **47/47 tests**, build clean, 0 console errors, E2E passed; 15 claims / 15 outbox events / 15 projections; MYR 336,515.70 exposure |
| 22 Dec (Round 2, `chubb_response2.txt`) | xUnit v3; `verify-ui.mjs`; `e2e-ui.mjs`; live Kafka/Worker verification | **101/101 tests** (47 + 54); Angular build clean; 0 UI errors; E2E claim `CLM-2026-ED794F2F` settled; 4 events seq 16–19; projection v4 `SETTLED`; 4 history rows; 19 `processed_events` |
| 22 Dec (Round 3, `chubb_response3.txt`) | Source inspection before writing; verification of endpoints, columns, Mermaid | 30 endpoints + `/health`; 11 domain tables; 3 projection tables; three docs written and checked |
| 22 Dec (Round 4, `chubb_response4.txt`) | `dotnet test`; browser E2E | **106/106 tests** (101 + 1 MoneyConverter + 4 approval); E2E passed, `ERROR_COUNT=0` |
| 22 Dec (architecture session) | Source inspection | 106 test cases (93 `[Fact]` + 13 `[InlineData]`); 15 seeded claims; 11 policies; `ARCHITECTURE-MAP.md` created, no app code changed |
| 23 Dec (reviewer feedback update) | `dotnet build`; local `dotnet test`; `npm run check:boundaries`; `scripts/run-e2e-docker.ps1`; JSON validation | Build 0 warnings/0 errors; local **111/111**; Docker Compose e2e **112/112** (0 skipped); boundary check passed; Postman JSON valid |
| Not verified | Production deployment, load/soak, multi-instance, DLQ, CI pipeline, Angular browser re-run on 23 Dec | Explicitly open; listed in §6 and `RESILIENCE.md` |

---

## 6. What I would do next

- Implement the JWT key ring with `kid` and shorter access tokens / refresh tokens or adopt the organisation's IdP (`DEPLOYMENT-DECISIONS.md` DD-1).
- Provision managed PostgreSQL instances and run migrations plus the full suite against the chosen version (DD-2).
- Move secrets to Key Vault / Secrets Manager and remove usable demo values from committed configuration (DD-3).
- Add a dead-letter topic and alerting for invalid events and outbox backlog (`RESILIENCE.md` §9).
- Add a CI workflow running build, tests, boundary check, Angular build and the Docker e2e script.
- Decide whether settlement start should emit a projection event (known status-lag limitation).
- Add browser-level E2E coverage to CI (the Playwright scripts were local only).
- Confirm the remaining seven business ambiguities from `BUSINESS_TESTING_REPORT.md` §7 (A-05 is resolved).
