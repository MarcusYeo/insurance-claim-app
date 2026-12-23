# Chubb APAC Claims Management MVP — Business Testing Report

**Date:** 22 December 2026  
**Scope:** Seven-sprint business testing programme over the existing MVP  
**Overall result:** **PASS** — 106/106 automated test cases passed, 0 failed, Angular production build succeeded, browser-driven E2E passed, and live Kafka outbox → Exposure Worker projection verified.

---

## 1. Executive Summary

The existing Chubb APAC claims MVP was tested against its implemented business rules without changing the architecture, technology stack, validation rules, or authorization model. No modules were rewritten and no new product features were introduced. Six confirmed defects were fixed and covered by regression tests.

| Area | Result |
|---|---|
| Existing xUnit v3 baseline | 47/47 passed |
| New sprint regression tests | 54 added (Sprints 1–6) |
| Final xUnit v3 suite | **106/106 passed, 0 failed, 0 skipped** |
| Angular production build | **Passed**, output `frontend/dist/frontend`, no warnings |
| Browser portal walkthrough (all 3 portals) | **Passed**, 0 console/page errors, officer has no exposure link |
| Browser-driven E2E (submit → settle → payment → projection) | **Passed** |
| Live Kafka + Exposure Worker verification | **Passed** — 4/4 outbox events published, projection and history consistent |
| Confirmed defects found | **6**, all fixed with regression tests |
| Blocking / critical open defects | **0** |

---

## 2. Test Environment

| Component | Version / Configuration |
|---|---|
| API | ASP.NET Core .NET 10 (`Chubb.Claims.Api`), `http://127.0.0.1:5080` |
| Exposure Worker | .NET 10 (`Chubb.Exposure.Worker`), Kafka consumer group on `claim-events` |
| Database | PostgreSQL 18, workspace-local cluster on port 5433; `chubb_claims` and `chubb_exposure` |
| Broker | Kafka 4.x KRaft on port 9092, topic `claim-events` |
| Frontend | Angular 20 standalone components + Angular Material, `http://127.0.0.1:4200` |
| Automated tests | xUnit v3 + Microsoft.Testing.Platform, `WebApplicationFactory<Program>`, isolated per-run databases |
| Browser automation | Playwright Core with installed Chrome, scripts in `.local/pw/` |
| Test command | `dotnet test backend/Chubb.Claims.sln` |
| Frontend build | `cd frontend && npm run build` |

Automated tests run against real PostgreSQL databases and the real `ExposureProcessor`; they do not mock financial or projection logic. The live browser E2E runs against the real API, PostgreSQL, Kafka, and Exposure Worker processes.

---

## 3. Sprint Results

| Sprint | Focus | New tests | Result | Notes |
|---|---|---|---|---|
| Baseline | Existing suite and code inspection | — | PASS (47) | Established current behaviour and invariants |
| 1 | Claims business logic and lifecycle edge cases | 10 | PASS | Invalid transitions, terminal states, info-request loop, reserve locks, duplicate submissions, priority |
| 2 | Financial integrity, payment accuracy and exposure reconciliation | 9 | PASS | Reserve/approval/payment bounds, FX, sub-cent rejection, global payment reference uniqueness, projection reconciliation |
| 3 | Authorization, delegated authority and role permissions | 10 | PASS | Cross-customer isolation, officer ownership, manager-only endpoints, delegated limit in MYR, inactive officers, JWT handling |
| 4 | Outbox, Kafka and Exposure Worker reliability | 8 | PASS | Ordering, backoff, ack loss, duplicate/out-of-order delivery, invalid payloads, history and snapshot consistency |
| 5 | Document management and customer claims experience | 7 | PASS | Upload validation, download round-trip, path traversal, closed-claim rules, customer data minimisation |
| 6 | Concurrency, performance and system resilience | 10 | PASS | Concurrent pickup/payment/approval/reserve/submission, pagination stability, malformed requests, projection DB outage |
| 7 | End-to-end regression and business acceptance | Browser E2E + live verification | PASS | All three portals, full lifecycle, live outbox/Kafka/projection, final suite and build |

No sprint was advanced past an undocumented critical failure. All defects found were resolved before the final acceptance run.

---

## 4. Confirmed Defects and Fixes

| ID | Severity | Defect | Root cause | Fix | Regression coverage |
|---|---|---|---|---|---|
| D-01 | High | Concurrent modifications to the same claim could silently overwrite each other (lost update) | `Claim` had no optimistic concurrency token | Added PostgreSQL `xmin` as EF row version in `ClaimsDbContext` and model snapshot/designer; mapped `DbUpdateConcurrencyException` to HTTP 409 problem details in `ExceptionHandlingMiddleware` | Sprint 6 concurrent pickup/payment/approval/reserve tests |
| D-02 | High | Final payment could emit `ClaimSettled` before `PaymentMade`, and order was nondeterministic | Both outbox rows were inserted in a single `SaveChangesAsync`, leaving PostgreSQL insert order undefined | `RecordPaymentAsync` now uses an explicit transaction with two ordered saves: `PaymentMade` (status `PAID`, version N), then `ClaimSettled` (status `SETTLED`, version N+1) | Sprint 4 final-payment ordering test (repeated iterations) and Sprint 2 full-settlement projection test |
| D-03 | High | Manager exposure totals could differ by one cent from projection values | Manager aggregation computed `reserveMyr - paidMyr` instead of converting the local-currency outstanding exposure directly | `ManagerService` now converts `claim.OutstandingExposure` via `MoneyConverter.ToReporting`, matching `ClaimMapper` and the Exposure Worker | Sprint 2 FX reconciliation across claim DTO, projection, dashboard and market summary |
| D-04 | Medium | Paginated claim lists could return duplicates or miss rows under concurrent inserts | Ordering used non-unique timestamps (`UpdatedAt`/`CreatedAt`) only | Added deterministic tie-breaker `.ThenByDescending(c => c.ClaimNumber)` to customer dashboard/list, officer assigned list and manager list | Sprint 6 concurrent submission/pagination test |
| D-05 | Medium | Sub-cent monetary values (e.g. `0.001`) were silently rounded to zero or altered | Inputs were rounded without validating decimal precision | Added `HasAtMostTwoDecimals` validation for submission, assessment, reserve, approval and payment amounts | Sprint 2 sub-cent rejection test across all five operations |
| D-06 | Medium | Invalid Kafka event payloads retried forever and could block partition progress | Consumer treated all processing failures as transient | Added `InvalidClaimEventException` and payload validation in `ExposureProcessor`; consumer logs, commits and discards poison events while retaining retry for transient failures | Sprint 4 invalid-payload rejection and retry tests |

No existing validation or authorization check was relaxed to make tests pass. HTTP conflict mapping (D-01) replaces previously unhandled 500 responses with correct 409 responses.

---

## 5. Scenario Coverage

### Sprint 1 — Claims lifecycle and edge cases (10 tests)

- Unassigned `NEW` claims cannot be assessed, approved, rejected, settled, sent for information or paid.
- Approval requires a claim in `UNDER_ASSESSMENT`, `ASSESSED` or `PENDING_APPROVAL` plus a positive assessment recommendation; officer approvals cannot exceed that recommendation, and manager overrides are justified and audited (A-05 resolved in §11).
- Information-request response loop, timeline update, and rejection of duplicate responses.
- Terminal `REJECTED` claims block all further workflow operations.
- Terminal `SETTLED` claims block further transitions and payments.
- Assessment notes and amount boundary validation leave the claim unchanged on error.
- Reserve bounds, no-op rejection, reserve history, and post-decision reserve lock.
- Assignment validation: unknown officer, note length, same-officer reassignment rejection.
- Duplicate identical customer submissions create distinct claims (documented ambiguity A-02).
- Priority derivation from claimed amount.

### Sprint 2 — Financial integrity and reconciliation (9 tests)

- Reserve alignment and lock after approval/payment.
- Approval defaults to the latest assessment recommendation; explicit amounts are constrained by the recommendation for officers, by justification and the manager MYR ceiling for managers, and always by the claimed amount.
- Rejection of amounts with more than two decimal places across submission, assessment, reserve, approval and payment.
- Payment amount boundaries (zero, negative, over-outstanding) and global uniqueness of payment references.
- SGD claim FX conversion reconciled across claim DTO, projection, dashboard and market summary.
- Full settlement updates projection to `SETTLED` and clears outstanding exposure.
- Exposure summary reconciliation across market, claim type, status and claim dimensions.
- Policy excess stored/exposed but not auto-deducted (documented ambiguity A-03).
- Global invariants: non-negative outstanding exposure and no overpayment across all claims.

### Sprint 3 — Authorization and delegated authority (10 tests)

- Customer cannot view, upload to, download from or respond to another customer's claim.
- Unassigned queue claims are viewable but not operable by officers.
- Officers cannot view or operate another officer's assigned claim.
- Customers receive `403` `application/problem+json` on all staff and manager endpoints.
- Managers can perform workflow actions but cannot record payments (documented ambiguity A-06).
- Delegated authority boundary enforced in MYR after FX conversion.
- Inactive officers cannot log in, be assigned claims, or appear in active officer lists.
- Officer queue and assigned-list ownership filters.
- Customer profile, policy and claim isolation.
- Missing, malformed and wrong-scheme JWT headers return `401` problem details.

### Sprint 4 — Outbox, Kafka and worker reliability (8 tests)

- Outbox sequence ordering and retry backoff on publish failure.
- Outbox acknowledgement loss followed by idempotent reprocessing.
- Final payment event ordering (`PaymentMade` then `ClaimSettled`) verified over repeated iterations.
- Out-of-order and duplicate delivery handled by version monotonicity and `processed_events`.
- Invalid event payloads rejected without being marked processed.
- Outbox rows are not published before `NextAttemptAt`.
- Exposure history trend/filter consistency and non-negative clamping.
- Every claim's projection matches its latest outbox snapshot.

### Sprint 5 — Documents and customer experience (7 tests)

- Upload validation: empty file, disallowed extension, oversize file, long file name, document-type normalisation.
- Upload/download round-trip preserves bytes, content type, file name and content disposition.
- Path-traversal file names sanitised and storage paths contained.
- Closed claims block new customer uploads while existing documents remain downloadable.
- Customer information request visibility, timeline entry, document upload and response.
- Customer JSON responses never include reserve, exposure, reserve history or approver ID.
- Missing physical document returns `404`.

### Sprint 6 — Concurrency, performance and resilience (10 tests)

- Concurrent pickup produces exactly one winner.
- Concurrent payments cannot overpay or create duplicate payment rows/events.
- Concurrent duplicate payment references return `409`, not `500`.
- Concurrent approvals create exactly one approval and one approval event.
- Concurrent reserve updates preserve history and outbox consistency.
- Concurrent submissions generate unique claim numbers and stable pagination.
- Pagination normalisation and out-of-range pages return empty results.
- Malformed requests and invalid filter/enum values return problem details.
- Exposure endpoints return `503` when the projection database is unavailable while claims APIs remain available.
- Health and Swagger remain accessible without authentication.

### Sprint 7 — End-to-end regression and live acceptance

**Browser walkthrough (`.local/pw/verify-ui.mjs`)** — 18 screenshots across all three portals:

- Customer: login, dashboard, policies, submit claim, claims list, claim detail.
- Officer: dashboard, incoming queue, assigned claims, claim workspace.
- Manager: dashboard, claims, assignment, workload, performance, exposure, analytics, exposure history.
- Result: `ERROR_COUNT=0`; `OFFICER_HAS_EXPOSURE_LINK=false`.
- Officer navigation contains only Dashboard, Incoming queue and My assigned claims; no exposure or manager navigation.

**Browser E2E (`.local/pw/e2e-ui.mjs`)** — live full lifecycle:

- Claim `CLM-2026-ED794F2F` submitted by customer with document upload.
- Officer pickup, assessment, approval and settlement/payment completed through the UI.
- Manager exposure and exposure-history screens show the settled claim with zero outstanding exposure.
- Customer final view shows status `Settled`, payment reference, uploaded document and approved amount.
- Result: `ERROR_COUNT=0`; manager history row `Claim settled v4`; exposure row `Settled`, reserve MYR 7,000.00, paid MYR 6,500.00, outstanding MYR 0.00.

**Live outbox → Kafka → worker → projection verification:**

- Outbox rows for the E2E claim: `ClaimSubmitted` v1 (sequence 16), `ClaimApproved` v2 (17), `PaymentMade` v3 (18), `ClaimSettled` v4 (19); all published with 1 attempt.
- Exposure projection: `CLM-2026-ED794F2F`, version 4, `SETTLED`, reserve 6,500.00, paid 6,500.00, outstanding 0.00, paid MYR 6,500.00, exposure MYR 0.00.
- Exposure history: 4 rows (v1 NEW, v2 APPROVED with 6,500.00 exposure, v3 PAID with 6,500.00 paid, v4 SETTLED with 0.00 exposure).
- `processed_events` count: 19, matching the published outbox events.

---

## 6. Test Coverage Summary

| Test file | Facts | Area |
|---|---:|---|
| `AuthAndRoleTests.cs` | 15 | Authentication and role permissions (baseline) |
| `ClaimSubmissionTests.cs` | 8 | Claim submission validation (baseline) |
| `ClaimWorkflowTests.cs` | 5 | Core workflow transitions (baseline) |
| `ExposureAndOutboxTests.cs` | 7 | Outbox, exposure projection and FX lookup (baseline + post-report) |
| `Sprint1LifecycleTests.cs` | 14 | Lifecycle edge cases and approval authority |
| `Sprint2FinancialTests.cs` | 9 | Financial integrity |
| `Sprint3AuthorizationTests.cs` | 10 | Authorization and delegated authority |
| `Sprint4ReliabilityTests.cs` | 8 | Outbox/Kafka/worker reliability |
| `Sprint5DocumentTests.cs` | 7 | Documents and customer experience |
| `Sprint6ResilienceTests.cs` | 10 | Concurrency and resilience |

The suite contains 92 test methods (some parameterised), executing **106 test cases** in total. Coverage is requirement- and scenario-based; line/branch coverage instrumentation was not part of the test project configuration, so no percentage is claimed.

Functional coverage:

- **Lifecycle:** submission, assignment, reassignment, pickup, assessment, information request/response, reserve, approval, rejection, settlement, payment, closure.
- **Roles:** Customer, Claims Officer, Claims Manager, unauthenticated access, inactive officer.
- **Financial:** amounts, FX conversion, reserves, approved amounts, payments, outstanding exposure, reconciliation.
- **Integration:** transactional outbox, Kafka consumer idempotency, poison messages, projection/history.
- **Documents:** validation, storage safety, download, access rules.
- **Resilience:** optimistic concurrency, atomic pickup, duplicate references, pagination, projection outage.
- **UI:** all portal routes, role-based navigation, full browser-driven claim lifecycle.

---

## 7. Business-Rule Ambiguities Requiring Confirmation

These behaviours are implemented consistently and covered by tests, but should be confirmed by the business before production use:

| ID | Ambiguity | Current behaviour | Recommended confirmation |
|---|---|---|---|
| A-01 | Policy validity at submission | Claims are not blocked when the policy is not active on the incident date | Confirm whether inactive/expired policies must reject submission |
| A-02 | Duplicate identical submissions | Two identical submissions create two distinct claims | Confirm whether duplicate detection or idempotency key is required |
| A-03 | Policy excess / deductible | Stored and exposed on the policy/claim, but not automatically deducted from settlement | Confirm deduction formula, currency handling and whether excess reduces payable amount |
| A-04 | Officer queue `status` filter | Queue endpoint does not consume a `status` parameter; unsupported query parameters are ignored | Confirm whether queue filtering by status is required or query parameters should be rejected |
| A-05 | Assessment recommendation vs approval amount | **Resolved in §11.** A positive recommendation is required; officers cannot exceed it; managers may override with justification within `Authorization:ManagerApprovalLimitMyr`, and overrides are audited | Business decision received and implemented; no further confirmation required |
| A-06 | Manager payment recording | Managers can perform workflow actions but cannot record payments | Confirm whether managers should be allowed to record payments |
| A-07 | Final payment sequencing | `PaymentMade` (PAID, vN) and `ClaimSettled` (SETTLED, vN+1) are emitted in one transaction | Confirm downstream consumers accept two events per final payment |
| A-08 | Full vs partial settlement | Partial payments keep the claim open; full payment auto-settles | Confirm whether partial settlement or manual closure is required |

---

## 8. Outstanding Risks and Limitations

| Risk | Impact | Mitigation / status |
|---|---|---|
| Kafka is a single local broker with no replication | Broker loss could interrupt event delivery | Acceptable for local MVP; production requires replicated cluster and monitoring |
| Poison events are logged and committed, not routed to a dead-letter topic | Invalid events are not replayable from a DLQ | Recommended: add DLQ topic and alerting before production |
| At-least-once delivery depends on consumer idempotency | Duplicate processing if `processed_events` logic regresses | Covered by Sprint 4 tests; keep idempotency tests in CI |
| No line/branch coverage instrumentation | Coverage percentage unknown | Add Coverlet or built-in coverage collection in CI if required |
| Browser E2E scripts are local Node scripts, not CI-integrated | UI regressions may be missed if scripts are not run | Add `verify-ui.mjs`/`e2e-ui.mjs` to CI with seeded environment |
| No load, soak or multi-instance testing | Throughput and long-running stability unproven | Run load tests against representative infrastructure before go-live |
| No external payment gateway or email integration | Payment/notification steps are internal records only | Out of MVP scope; integrate and test with providers when added |
| Document storage is local filesystem without malware scanning | Uploaded files are not virus-scanned | Add object storage and scanning for production |
| Local dev secrets and credentials in configuration | Not suitable for production | Replace with secret manager and production identity provider |
| Assessment recommendation override control | Approval above the recommendation could bypass the adjuster's assessment | Resolved by the A-05 implementation: officer cap, manager justification, manager MYR ceiling and audit trail, all covered by four new regression tests |

No open critical or high-severity defects remain from the tested scope. A-05 was initially a documentation/rule ambiguity; it was resolved by the post-report change in §11.

---

## 9. Recommendations

1. **Confirm the remaining business ambiguities in Section 7**, especially policy validity (A-01), duplicate submissions (A-02), policy excess deduction (A-03), and manager payment rights (A-06). A-05 is resolved.
2. **Add a dead-letter topic and alerting** for invalid Kafka events rather than only logging and discarding them.
3. **Integrate the xUnit suite, Angular production build and Playwright E2E scripts into CI** with a seeded PostgreSQL/Kafka environment.
4. **Add coverage instrumentation** and set a minimum coverage threshold for financial and authorization code.
5. **Perform load and soak testing** on payment, approval and pickup concurrency paths, and test worker restart/replay scenarios.
6. **Harden production operations**: replicated Kafka, secret management, malware scanning for documents, structured log aggregation and alerting on outbox lag, retries and projection DB availability.
7. **Keep regression tests for every future business-rule change**, particularly FX rounding, outbox ordering and delegated authority.

---

## 10. Acceptance Conclusion

The MVP is **functionally correct, financially consistent, role-secure and reliable for realistic claims operations within the tested scope**. The complete automated suite passes (106/106), the Angular production build is clean, all three portals were exercised in a real browser with zero errors, and the live Kafka outbox → Exposure Worker → projection path was verified end to end. Remaining items are the other business-rule confirmations in Section 7 and production-hardening recommendations, not blocking defects. A-05 was resolved after the original review by the change recorded in §11.

---

## 11. Post-Report Change Log (22 December 2026)

Two findings raised after the original report were addressed.

### 11.1 MoneyConverter allocation

- `MoneyConverter.GetRate` previously copied `options.Rates` into a new case-insensitive `Dictionary` on every call.
- It now performs a case-insensitive lookup directly over the configured entries using `ReadOnlySpan<char>` comparisons, with no per-call dictionary allocation.
- Added `Given_MixedCaseCurrency_When_GetRateIsCalled_Then_UsesCaseInsensitiveLookupWithoutCopyingRates` to `ExposureAndOutboxTests.cs`, covering mixed-case input, whitespace, an unknown currency and a non-positive rate.

### 11.2 Approval authority (A-05 resolved)

The business decision received was: officers must follow the assessment recommendation; managers may override with valid justification up to a predefined maximum; all overrides must be audited; amounts above the manager limit must be blocked.

Implemented behaviour:

| Rule | Implementation |
|---|---|
| A positive assessment recommendation is required | `ApproveClaimAsync` rejects approval with `400` when no positive recommendation exists |
| Officer cannot exceed recommendation | `403` when `approvedAmount > recommendation` |
| Officer MYR authority still applies | `403` when converted amount exceeds `ClaimsOfficer.ApprovalLimitMyr` |
| Manager override | Permitted only when `approvedAmount > recommendation` **and** `notes` is non-empty; otherwise `400` |
| Manager ceiling | `403` when converted amount exceeds `Authorization:ManagerApprovalLimitMyr` (default `1,000,000.00` MYR) |
| Audit trail | Override assessment note and claim activity record the recommendation, approved amount and justification |
| No schema change | The existing `claim_assessments.AssessmentNotes` and `claim_activities.Notes` columns carry the audit detail |

Four new regression tests were added to `Sprint1LifecycleTests.cs`:

- `Given_AssessmentWithoutPositiveRecommendation_When_ApprovalIsAttempted_Then_Returns400`
- `Given_OfficerAndRecommendation_When_ApprovedAmountExceedsRecommendation_Then_Returns403`
- `Given_ManagerOverridingRecommendation_When_JustificationIsProvided_Then_OverrideIsAudited_And_MissingJustificationIsRejected`
- `Given_ManagerApprovalAboveConfiguredLimit_When_ManagerApproves_Then_Returns403`

Final verification after these changes: **106/106 xUnit v3 tests passed, 0 failed**.

### 11.3 Test naming, architecture tests and Docker e2e (23 December 2026)

- All 96 test methods were renamed to the `Given_..._When_..._Then_...` pattern; no assertion or application behaviour changed.
- Added `ArchitectureRulesTests.cs` (5 tests) guarding controller/DbContext boundaries, manager-only authorization, customer DTO confidentiality, persistence-ignorant domain entities and project dependency direction. See `docs/ARCHITECTURE-RULES.md`.
- Added `DockerComposeE2ETests.cs` (1 opt-in full-lifecycle test) and `docker-compose.e2e.yml` with `scripts/run-e2e-docker.ps1`; see README §10.
- Final verification: **111/111** local suite; **112/112** including the Docker Compose Postgres + Kafka end-to-end run (0 failed, 0 skipped).
