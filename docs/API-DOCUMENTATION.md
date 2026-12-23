# Chubb APAC Claims API — API Documentation

**Version:** 1.0 · **Date:** 22 December 2026 · **API version:** `v1`  
**Source of truth:** `backend/src/Chubb.Claims.Api` controllers, DTOs, services, `Program.cs`, EF Core migrations and `appsettings.json`.

This document describes only endpoints and behaviour that are implemented in the current MVP.

---

## 1. API Overview

| Item | Implemented value |
|---|---|
| Base URL | `http://localhost:5080/api/v1` |
| Configured Kestrel URL | `http://localhost:5080` (`appsettings.json:Urls`) |
| Health check | `GET /health` — anonymous, returns `{ "status": "ok", "service": "Chubb.Claims.Api", "time": "..." }` |
| Swagger UI | `http://localhost:5080/swagger` — anonymous; OpenAPI document `/swagger/v1/swagger.json` |
| CORS | `http://localhost:4200`, `http://127.0.0.1:4200`; any header/method |
| Request/response | `application/json`; document upload uses `multipart/form-data`; download returns the stored content type |
| Enum serialization | `JsonStringEnumConverter` — enums are sent as names such as `MOTOR`, `NEW`, `PENDING_APPROVAL` |
| Reporting currency | `MYR`; configured FX rates convert local currency amounts to MYR with `amount / rate`, rounded to 2 decimals (`MidpointRounding.AwayFromZero`) |
| Error format | RFC 7807 `application/problem+json` |
| Database migration | `ClaimsDbContext.Database.MigrateAsync()` runs at API startup; demo seeding is controlled by `Database:SeedDemoData` (default `true`) |

### 1.1 Authentication scheme

All `/api/v1/**` endpoints except `POST /api/v1/auth/login` require:

```http
Authorization: Bearer <accessToken>
```

`/health` and Swagger are anonymous.

---

## 2. JWT Authentication and Role-Based Authorization

### 2.1 Login

`POST /api/v1/auth/login` — anonymous.

```json
{
  "email": "aisha.rahman@example.com",
  "password": "Customer@123"
}
```

Successful response `200 OK`:

```json
{
  "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
  "tokenType": "Bearer",
  "expiresAt": "2026-12-22T08:30:00+00:00",
  "user": {
    "id": "6d2f7a3b-8c1e-4b2a-9f10-0a1b2c3d4e5f",
    "email": "aisha.rahman@example.com",
    "fullName": "Aisha Rahman",
    "role": "CUSTOMER",
    "customerId": "11111111-1111-1111-1111-111111111111",
    "officerId": null,
    "market": "MY"
  }
}
```

Invalid or inactive accounts return `401` with `title: "Invalid credentials"`. Missing email/password returns `400`.

### 2.2 JWT claims and validation

`JwtTokenService` issues an HMAC-SHA256 JWT with issuer `Chubb.Claims.Api`, audience `Chubb.Claims.Client`, and a configured expiry of **480 minutes**. Validation enforces issuer, audience, signing key and lifetime, with 30 seconds of clock skew.

| Claim | Source | Purpose |
|---|---|---|
| `sub`, `NameIdentifier` | `User.Id` | Authenticated user identity |
| `email`, `ClaimTypes.Email` | `User.Email` | Display / audit |
| `ClaimTypes.Name` | `User.FullName` | Actor display name in activities and audit fields |
| `ClaimTypes.Role`, `role` | `User.Role` | Authorization (`CUSTOMER`, `CLAIMS_OFFICER`, `CLAIMS_MANAGER`) |
| `customerId` | `Customer.Id` | Customer-scoped data access |
| `officerId` | `ClaimsOfficer.Id` | Officer ownership checks |
| `market` | Customer or officer market | Context only; market data access is not filtered by this claim |

`GET /api/v1/auth/me` returns the current `AuthUserDto` and re-checks that the user is still active (`401` otherwise).

### 2.3 Role permissions

| Capability | CUSTOMER | CLAIMS_OFFICER | CLAIMS_MANAGER |
|---|---|---|---|
| `/auth/me` | Yes | Yes | Yes |
| Own profile, policies, dashboard, claims | Yes | — | — |
| Submit claim, respond to information request | Yes | — | — |
| Upload/download documents | Own claims only | Assigned claims or unassigned `NEW` queue claims | Any claim |
| View assigned claim detail | Own claims only | Assigned claims or unassigned `NEW` queue claims | Any claim |
| Incoming queue (`/claims/queue`) | — | Yes | Yes |
| Assigned list and officer dashboard | — | Yes | — |
| Pickup from queue | — | Yes | — |
| Request information | — | Assigned officer only | — |
| Record payment | — | Assigned officer only | — |
| Assign/reassign claim | — | — | Yes |
| Assess, reserve, approve, reject, begin settlement | — | Assigned officer only | Yes |
| Manager dashboard/workload/performance/claims/officers | — | — | Yes |
| Exposure and exposure history | — | — | Yes |

Additional enforced rules:

- Customer cross-claim access returns `404` (not `403`) to avoid disclosing claim existence.
- Officers cannot operate on claims assigned to another officer or on claims already assigned; `403` is returned.
- Unassigned `NEW` claims are visible in the queue and readable, but not operable until picked up or assigned.
- A claim with status `REJECTED` or `SETTLED` is terminal: no further workflow transition, document upload by customer, or payment.
- Officers may not view or call any `/api/v1/manager/**` route; the Angular officer portal also has no exposure navigation item.
- Managers can run workflow actions but cannot record payments; payment endpoints require `CLAIMS_OFFICER` and assigned-officer ownership.
- Approval requires a positive assessment recommendation. Officer approvals are bounded by both that recommendation and `ClaimsOfficer.ApprovalLimitMyr` after conversion to MYR. Managers may override the recommendation with a justification, subject to `Authorization:ManagerApprovalLimitMyr`; overrides are audited.

---

## 3. Cross-Cutting Conventions

### 3.1 Pagination

Endpoints returning `PagedResult<T>` accept `page` (default `1`) and `pageSize` (default `20`). `Paging.Normalize` maps `page < 1` to `1`, and `pageSize < 1` or `> 100` to `20`.

```json
{
  "items": [ /* ... */ ],
  "page": 1,
  "pageSize": 20,
  "totalCount": 42,
  "totalPages": 3
}
```

Default ordering:

| Endpoint | Order |
|---|---|
| `GET /customers/me/dashboard` recent claims | `UpdatedAt DESC`, `ClaimNumber DESC` (top 5) |
| `GET /claims/my` | `UpdatedAt DESC`, `CreatedAt DESC`, `ClaimNumber DESC` |
| `GET /claims/queue` | `CreatedAt ASC`, `ClaimNumber ASC` (oldest first) |
| `GET /claims/assigned` | `UpdatedAt DESC`, `CreatedAt DESC`, `ClaimNumber DESC` |
| `GET /manager/claims` | `UpdatedAt DESC`, `CreatedAt DESC`, `ClaimNumber DESC` |
| `GET /manager/exposure/history` events | `OccurredAt DESC`, `ProcessedAt DESC` |

`ClaimNumber` is the deterministic tie-breaker on all paged claim lists.

### 3.2 Filtering

Enum query values are parsed case-insensitively; an invalid value returns `400` listing allowed values.

| Enum | Allowed values |
|---|---|
| `ClaimType` / `PolicyType` | `MOTOR`, `PROPERTY` |
| `ClaimStatus` | `SUBMITTED`, `NEW`, `ASSIGNED`, `UNDER_ASSESSMENT`, `PENDING_INFORMATION`, `CUSTOMER_RESPONDS`, `ASSESSED`, `PENDING_APPROVAL`, `APPROVED`, `REJECTED`, `SETTLEMENT`, `PAID`, `SETTLED` |
| `ClaimPriority` | `LOW`, `MEDIUM`, `HIGH`, `CRITICAL` |

- `market` is trimmed and upper-cased before comparison.
- `dateFrom` / `dateTo` are `DateOnly` values (`YYYY-MM-DD`); `dateTo` is inclusive for the whole day. Both filter on `Claim.CreatedAt`.
- `search` matches claim number, customer full name, policy number and description (case-insensitive substring).
- `overdue=true` filters non-terminal claims created more than 7 days ago.
- At submission, priority is derived from the claimed amount in MYR: `>= 100000` → `CRITICAL`, `>= 25000` → `HIGH`, otherwise `MEDIUM`.
- `GET /manager/exposure/history`: `days` is clamped to `1..90`; `eventType` is compared exactly; `market` is upper-cased; `claimId` is a GUID.
- Query parameters not declared by an action are ignored by ASP.NET model binding. For example, `status` is not a parameter of `GET /claims/queue`.

### 3.3 Errors

All errors use `application/problem+json`:

```json
{
  "type": "about:blank",
  "title": "Conflict",
  "status": 409,
  "detail": "Claim is no longer available in the incoming queue.",
  "instance": "/api/v1/claims/8c9f.../pickup",
  "traceId": "0HNN1234567890"
}
```

Model-binding failures add an `errors` object keyed by property/parameter.

| Status | When it occurs |
|---|---|
| `400` | Invalid model state, invalid enum filter, malformed body, failed business validation (amount, text length, dates, file type/size) |
| `401` | Missing/invalid/expired JWT; inactive user; invalid credentials |
| `403` | Authenticated but role or ownership check failed; officer approval limit exceeded |
| `404` | Claim/policy/document not found or not visible to the caller |
| `409` | Invalid state transition, duplicate payment reference, no-op reserve/assignment, concurrent modification, unique-constraint conflict |
| `503` | Exposure projection database unavailable; claims APIs remain available |
| `500` | Unexpected exception; logged with `traceId` |

`DbUpdateConcurrencyException` is mapped to `409` ("This claim was modified by another operation..."), and PostgreSQL unique violations to `409` ("Check for a duplicate reference...").

### 3.4 Monetary rules

- Monetary request values must have **at most two decimal places**; extra precision is rejected rather than silently rounded.
- Claimed amount must be `> 0` and `<= Policy.CoverageLimit`.
- Reserve must be `>= 0`, `<= ClaimedAmount`, and cannot change after decision or first payment.
- Approved amount must be `> 0`, `<= ClaimedAmount`, and for officers `<= ApprovalLimitMyr` after FX conversion.
- Payment amount must be `> 0` and `<= EstimatedReserve - TotalPaid`.
- `OutstandingExposure = max(0, EstimatedReserve - TotalPaid)`.
- Payment references are globally unique across all claims.

---

## 4. Endpoint Inventory

| # | Method | Route | Roles | Success | Description |
|---:|---|---|---|---:|---|
| 1 | POST | `/auth/login` | Anonymous | 200 | Authenticate and issue JWT |
| 2 | GET | `/auth/me` | Any | 200 | Current user profile |
| 3 | GET | `/customers/me` | CUSTOMER | 200 | Customer profile with policy counts |
| 4 | GET | `/customers/me/dashboard` | CUSTOMER | 200 | Customer KPIs and 5 recent claims |
| 5 | GET | `/policies/my` | CUSTOMER | 200 | Customer policies, optional `type` |
| 6 | GET | `/claims/my` | CUSTOMER | 200 | Own claims, paged/filterable |
| 7 | POST | `/claims` | CUSTOMER | 201 | Submit a new claim |
| 8 | GET | `/claims/queue` | OFFICER, MANAGER | 200 | Unassigned `NEW` claims, paged |
| 9 | GET | `/claims/assigned` | OFFICER | 200 | Officer's assigned claims, paged |
| 10 | GET | `/claims/officer/dashboard` | OFFICER | 200 | Officer KPIs and approval limit |
| 11 | GET | `/claims/{id}` | CUSTOMER, OFFICER, MANAGER | 200 | Role-shaped claim detail |
| 12 | POST | `/claims/{id}/documents` | CUSTOMER, OFFICER, MANAGER | 201 | Upload document (multipart) |
| 13 | GET | `/claims/{id}/documents/{documentId}/download` | CUSTOMER, OFFICER, MANAGER | 200 | Download document bytes |
| 14 | POST | `/claims/{id}/additional-information` | CUSTOMER | 200 | Respond to information request |
| 15 | POST | `/claims/{id}/pickup` | OFFICER | 200 | Atomically pick up a queued claim |
| 16 | POST | `/claims/{id}/assign` | MANAGER | 200 | Assign or reassign to active officer |
| 17 | POST | `/claims/{id}/assess` | OFFICER, MANAGER | 200 | Add assessment; optionally submit for approval |
| 18 | POST | `/claims/{id}/request-information` | OFFICER | 200 | Request information from customer |
| 19 | POST | `/claims/{id}/reserve` | OFFICER, MANAGER | 200 | Change reserve and append history |
| 20 | POST | `/claims/{id}/approve` | OFFICER, MANAGER | 200 | Approve claim and amount |
| 21 | POST | `/claims/{id}/reject` | OFFICER, MANAGER | 200 | Reject claim (terminal) |
| 22 | POST | `/claims/{id}/settlement` | OFFICER, MANAGER | 200 | Move approved claim to `SETTLEMENT` |
| 23 | POST | `/claims/{id}/payments` | OFFICER | 200 | Record payment; auto-settle when fully paid |
| 24 | GET | `/manager/dashboard` | MANAGER | 200 | Portfolio KPIs, breakdowns, exposure |
| 25 | GET | `/manager/workload` | MANAGER | 200 | Active officers and their workloads |
| 26 | GET | `/manager/performance` | MANAGER | 200 | Officer performance, optional date range |
| 27 | GET | `/manager/claims` | MANAGER | 200 | All claims, paged/filterable |
| 28 | GET | `/manager/officers` | MANAGER | 200 | Active officer list |
| 29 | GET | `/manager/exposure` | MANAGER | 200 | Liability exposure and breakdowns |
| 30 | GET | `/manager/exposure/history` | MANAGER | 200 | Exposure trend and event history, paged |
| — | GET | `/health` | Anonymous | 200 | Liveness response |

All routes in the table are prefixed with `/api/v1` except `/health`.

---

## 5. Endpoint Reference

### 5.1 Authentication

#### `GET /api/v1/auth/me`

No parameters. Returns `AuthUserDto` (see §2.1). `401` if token user is inactive.

### 5.2 Customer endpoints

#### `GET /api/v1/customers/me`

Returns:

```json
{
  "id": "11111111-1111-1111-1111-111111111111",
  "userId": "6d2f7a3b-8c1e-4b2a-9f10-0a1b2c3d4e5f",
  "fullName": "Aisha Rahman",
  "email": "aisha.rahman@example.com",
  "phone": "+60123456789",
  "market": "MY",
  "memberSince": "2025-03-01T00:00:00+00:00",
  "activePolicies": 2,
  "totalPolicies": 3
}
```

#### `GET /api/v1/customers/me/dashboard`

Returns `CustomerDashboardDto`; `recentClaims` is the top 5 `CustomerClaimSummaryDto` rows.

```json
{
  "activePolicies": 2,
  "totalSubmittedClaims": 3,
  "underAssessmentClaims": 1,
  "pendingInformationClaims": 0,
  "approvedClaims": 1,
  "rejectedClaims": 0,
  "settledClaims": 1,
  "recentClaims": [ /* CustomerClaimSummaryDto */ ]
}
```

#### `GET /api/v1/policies/my`

| Parameter | Type | Description |
|---|---|---|
| `type` | string, optional | `MOTOR` or `PROPERTY`; invalid values return `400` |

Returns `PolicyDto[]`, ordered by currently-active state then `EndDate`.

```json
[
  {
    "id": "22222222-2222-2222-2222-222222222222",
    "policyNumber": "POL-MY-MOTOR-0001",
    "policyType": "MOTOR",
    "productName": "Motor Comprehensive",
    "market": "MY",
    "currency": "MYR",
    "riskDescription": "Personal vehicle",
    "coverageLimit": 120000.00,
    "coverageLimitMyr": 120000.00,
    "excess": 1000.00,
    "startDate": "2026-01-01",
    "endDate": "2026-12-31",
    "isActive": true,
    "isCurrentlyActive": true,
    "status": "ACTIVE",
    "claimsCount": 2
  }
]
```

#### `GET /api/v1/claims/my`

| Parameter | Type | Default | Description |
|---|---|---:|---|
| `status` | enum string | — | Filter by exact claim status |
| `page` | int | 1 | Page number |
| `pageSize` | int | 20 | 1–100; other values normalized to 20 |

Returns `PagedResult<CustomerClaimSummaryDto>`.

#### `POST /api/v1/claims`

Request body:

```json
{
  "policyId": "22222222-2222-2222-2222-222222222222",
  "claimType": "MOTOR",
  "incidentDate": "2026-12-20",
  "description": "Collision with another vehicle during heavy rain.",
  "claimedAmount": 6500.00
}
```

Validation: policy must belong to the customer and be active today; incident date must not be in the future and must fall within the policy period; `claimType` must match `PolicyType`; description 10–4000 characters; amount rules from §3.4. Returns `201 Created` with `CustomerClaimDetailDto` and a `Location` header pointing at `GET /claims/{id}`. New claims are persisted as `NEW` with version `1` and a `ClaimSubmitted` outbox event.

#### `GET /api/v1/claims/{id}`

Returns `CustomerClaimDetailDto` for customers, `ClaimDetailDto` for officers/managers. Customer detail includes documents, assessments, payments, activities, information-request fields and MYR approved/paid amounts; it deliberately excludes reserve, reserve history, exposure and approver ID. Cross-customer access returns `404`.

#### `POST /api/v1/claims/{id}/additional-information`

Allowed only while the claim is `PENDING_INFORMATION` and the caller owns it.

```json
{ "message": "I have uploaded the repair estimate and police report." }
```

Message length 2–4000. Returns updated `CustomerClaimDetailDto` with status `CUSTOMER_RESPONDS`; duplicate responses return `409`.

#### `POST /api/v1/claims/{id}/documents`

`Content-Type: multipart/form-data`.

| Form field | Type | Description |
|---|---|---|
| `File` | file | Required, non-empty; allowed extensions `.pdf`, `.jpg`, `.jpeg`, `.png`, `.webp`, `.doc`, `.docx`, `.txt`; max 10 MB |
| `DocumentType` | string | Optional; defaults to `Supporting document`; truncated to 80 characters |

Response `201`:

```json
{
  "id": "33333333-3333-3333-3333-333333333333",
  "claimId": "8c9f0000-0000-0000-0000-000000000001",
  "fileName": "repair-estimate.pdf",
  "contentType": "application/pdf",
  "fileSize": 18432,
  "documentType": "Repair estimate",
  "uploadedByName": "Aisha Rahman",
  "uploadedAt": "2026-12-21T09:15:00+00:00"
}
```

Customers cannot upload to terminal claims (`409`); officers can upload only to assigned or unassigned `NEW` claims; managers can upload to any claim.

#### `GET /api/v1/claims/{id}/documents/{documentId}/download`

No parameters. Streams the original file with original file name/content type. `404` if the claim, document metadata, or physical file is missing.

### 5.3 Officer endpoints

#### `GET /api/v1/claims/queue`

| Parameter | Type | Description |
|---|---|---|
| `claimType` | enum | `MOTOR` / `PROPERTY` |
| `market` | string | Upper-cased market code |
| `priority` | enum | `LOW` / `MEDIUM` / `HIGH` / `CRITICAL` |
| `search` | string | Substring search |
| `dateFrom`, `dateTo` | date | Created-date range |
| `page`, `pageSize` | int | Pagination |

Fixed scope: `AssignedOfficerId == null && Status == NEW`. Returns `PagedResult<ClaimSummaryDto>`.

#### `GET /api/v1/claims/assigned`

Supports `status`, `claimType`, `market`, `priority`, `search`, `overdue`, `dateFrom`, `dateTo`, `page`, `pageSize`. Fixed scope: claims where `AssignedOfficerId` equals the caller's officer ID.

#### `GET /api/v1/claims/officer/dashboard`

Returns `OfficerDashboardDto`:

```json
{
  "totalAssignedClaims": 4,
  "newClaimsInQueue": 6,
  "underAssessmentClaims": 2,
  "pendingDocumentsClaims": 1,
  "pendingApprovalClaims": 1,
  "overdueClaims": 0,
  "highValueClaims": 2,
  "approvalLimitMyr": 50000.00
}
```

#### `POST /api/v1/claims/{id}/pickup`

No body. Uses a conditional `ExecuteUpdateAsync` inside a transaction; exactly one concurrent caller can win. `409` if already picked up, `404` if the claim does not exist. Returns `ClaimDetailDto` with status `ASSIGNED`.

#### `POST /api/v1/claims/{id}/request-information`

Assigned officer only; allowed from `ASSIGNED`, `UNDER_ASSESSMENT`, `CUSTOMER_RESPONDS`, `ASSESSED`, `PENDING_APPROVAL`.

```json
{ "message": "Please provide the original purchase invoice for the damaged item." }
```

Message 5–2000 characters. Returns `ClaimDetailDto` with status `PENDING_INFORMATION`; prior customer response fields are cleared.

#### `POST /api/v1/claims/{id}/payments`

Assigned officer only; allowed from `APPROVED`, `SETTLEMENT`, `PAID`.

```json
{
  "amount": 6500.00,
  "paymentReference": "PAY-2026-000184",
  "paymentMethod": "Bank transfer",
  "notes": "Full settlement paid to claimant."
}
```

`paymentMethod` defaults to `Bank transfer`; reference 2–80 characters and globally unique. Amount must be positive and not exceed remaining reserve. Returns `ClaimDetailDto`. A full payment emits `PaymentMade` (status `PAID`, version N) followed by `ClaimSettled` (status `SETTLED`, version N+1) in one transaction; partial payments leave the claim `PAID` with remaining balance.

### 5.4 Shared workflow endpoints (officer + manager)

#### `POST /api/v1/claims/{id}/assign` — manager only

```json
{
  "officerId": "44444444-4444-4444-4444-444444444444",
  "notes": "Please assess the vehicle damage."
}
```

Officer must exist and be active. Notes ≤ 1000 characters. Reassigning to the current officer returns `409`; terminal claims cannot be assigned. Returns `ClaimDetailDto`.

#### `POST /api/v1/claims/{id}/assess`

```json
{
  "assessmentNotes": "Vehicle inspection confirms repairable damage.",
  "recommendedAmount": 6500.00,
  "submitForApproval": true
}
```

Notes 5–4000 characters; recommended amount optional, non-negative, ≤ claimed amount, ≤ 2 decimals. `submitForApproval=true` requires a recommendation > 0 and moves status to `PENDING_APPROVAL`; otherwise status becomes `UNDER_ASSESSMENT` (or remains `PENDING_APPROVAL`). New/assigned claims must already have an assigned officer. Returns `ClaimDetailDto`.

#### `POST /api/v1/claims/{id}/reserve`

```json
{
  "estimatedReserve": 6500.00,
  "reason": "Aligned reserve to assessment recommendation."
}
```

Reserve rules from §3.4; reason 3–1000 characters; same-value update returns `409`. Increments claim version, appends reserve history and a `ReserveChanged` event. Returns `ClaimDetailDto`.

#### `POST /api/v1/claims/{id}/approve`

```json
{
  "approvedAmount": 6500.00,
  "notes": "Approved within delegated authority."
}
```

A positive assessment recommendation is required. `approvedAmount` is optional and defaults to that recommendation. Officers cannot approve above the recommendation (`403`); managers may override it up to the claimed amount when `notes` contains a justification (`400` otherwise). All approvals are also bounded by `> 0`, at most two decimals, `<= ClaimedAmount`, and the approver's MYR authority: officer `ApprovalLimitMyr`, manager `Authorization:ManagerApprovalLimitMyr` (default `1,000,000.00`). Overrides are recorded in the approval assessment note and activity timeline with the recommendation and justification. On success: status `APPROVED`, reserve set to approved amount, version incremented, `ClaimApproved` event emitted. Returns `ClaimDetailDto`.

#### `POST /api/v1/claims/{id}/reject`

```json
{ "reason": "Incident is not covered under the policy terms." }
```

Reason 5–2000 characters; claims with payments cannot be rejected. On success: status `REJECTED`, reserve and approved amount set to `0`, version incremented, `ClaimRejected` event emitted. Returns `ClaimDetailDto`.

#### `POST /api/v1/claims/{id}/settlement`

No body. Only an `APPROVED` claim can move to `SETTLEMENT`; no version increment or outbox event. Returns `ClaimDetailDto`.

### 5.5 Manager endpoints

#### `GET /api/v1/manager/dashboard`

Returns `ManagerDashboardDto` with KPIs, status/market/type breakdowns, top 6 high-value active claims, and manager-only exposure totals sourced from the projection database.

```json
{
  "totalClaims": 15,
  "newClaims": 4,
  "outstandingClaims": 12,
  "pendingApprovalClaims": 2,
  "overdueClaims": 1,
  "highValueClaims": 6,
  "settledClaims": 1,
  "rejectedClaims": 1,
  "totalClaimedMyr": 1850000.00,
  "totalEstimatedReservesMyr": 410000.00,
  "totalPaymentsMyr": 75000.00,
  "totalApprovedMyr": 410000.00,
  "averageProcessingDays": 3.2,
  "decidedClaims": 6,
  "outstandingLiabilityExposureMyr": 336515.70,
  "lastExposureUpdateAt": "2026-12-21T16:30:00+00:00",
  "reportingCurrency": "MYR",
  "claimsByStatus": [ /* StatusCountDto */ ],
  "claimsByMarket": [ /* MarketBreakdownDto */ ],
  "claimsByType": [ /* ClaimTypeBreakdownDto */ ],
  "recentHighValueClaims": [ /* ClaimSummaryDto */ ]
}
```

#### `GET /api/v1/manager/workload`

Returns `ManagerWorkloadDto` with `UnassignedNewClaims`, `TotalActiveClaims`, `GeneratedAt` and one `OfficerWorkloadDto` per active officer.

#### `GET /api/v1/manager/performance`

| Parameter | Type | Description |
|---|---|---|
| `from` | DateTimeOffset, optional | Inclusive lower bound on `Claim.CreatedAt` |
| `to` | DateTimeOffset, optional | Inclusive upper bound on `Claim.CreatedAt` |

Returns `ManagerPerformanceDto` with team and per-officer approval rates, decisions, average processing days and MYR totals.

#### `GET /api/v1/manager/claims`

Parameters: `status`, `market`, `claimType`, `priority`, `assignedOfficerId` (GUID), `unassigned` (bool), `overdue` (bool), `search`, `dateFrom`, `dateTo`, `page`, `pageSize`. Returns `PagedResult<ClaimSummaryDto>` across all claims.

#### `GET /api/v1/manager/officers`

Returns active `OfficerDto[]` sorted by full name; includes `ApprovalLimitMyr`.

#### `GET /api/v1/manager/exposure`

Returns `ExposureResponseDto` sourced from `chubb_exposure`, not from the claims database:

```json
{
  "reportingCurrency": "MYR",
  "summary": {
    "claimCount": 15,
    "openClaimCount": 12,
    "claimedMyr": 1850000.00,
    "estimatedReserveMyr": 410000.00,
    "approvedMyr": 410000.00,
    "totalPaidMyr": 75000.00,
    "outstandingExposureMyr": 336515.70,
    "lastUpdatedAt": "2026-12-21T16:30:00+00:00"
  },
  "byMarket": [ /* MarketExposureDto */ ],
  "byClaimType": [ /* ClaimTypeExposureDto */ ],
  "byStatus": [ /* StatusExposureDto */ ],
  "byClaim": [ /* top 500 ClaimExposureDto by outstanding MYR */ ]
}
```

If the projection schema does not exist, an empty response is returned; if the database is unreachable, `503` is returned.

#### `GET /api/v1/manager/exposure/history`

| Parameter | Type | Default | Description |
|---|---|---:|---|
| `days` | int | 14 | Clamped to 1–90; trend window ending today |
| `eventType` | string | — | Exact event type filter |
| `market` | string | — | Upper-cased market filter |
| `claimId` | GUID | — | Claim filter |
| `page`, `pageSize` | int | 1 / 20 | Pagination for `events` |

Returns `ExposureHistoryResponseDto` with a daily `trend` (latest snapshot per claim carried forward) and paged `events`.

```json
{
  "reportingCurrency": "MYR",
  "lastUpdatedAt": "2026-12-21T16:30:00+00:00",
  "trend": [
    {
      "date": "2026-12-21",
      "estimatedReserveMyr": 410000.00,
      "totalPaidMyr": 75000.00,
      "outstandingExposureMyr": 336515.70,
      "events": 5
    }
  ],
  "events": { "items": [ /* ExposureHistoryItemDto */ ], "page": 1, "pageSize": 20, "totalCount": 19, "totalPages": 1 }
}
```

### 5.6 Worked Example — Approve a Claim (`POST /api/v1/claims/{id}/approve`)

This endpoint is used as the worked example because it exercises the API's main concerns in one call: JWT authentication, role authorization, assigned-officer ownership, delegated authority in MYR, business validation, a state transition, and an outbox event.

#### Endpoint facts

| Item | Value |
|---|---|
| Method and path | `POST /api/v1/claims/{id}/approve` |
| Controller action | `ClaimsController.Approve` → `ClaimService.ApproveClaimAsync` |
| Authentication | `Authorization: Bearer <accessToken>` |
| Allowed roles | `CLAIMS_OFFICER` (assigned officer only) and `CLAIMS_MANAGER` (any claim) |
| Request content type | `application/json` |
| Success response | `200 OK` with `ClaimDetailDto` |
| Idempotent | No. A second approval returns `409` because the claim is no longer in an approvable status |
| Side effects | Status becomes `APPROVED`; `EstimatedReserve` is set to the approved amount; `Version` increments; a `ClaimApproved` outbox row is written in the same transaction; a `ClaimAssessment` with decision `Approved` and a `ClaimActivity` are appended |

#### Path parameter

| Name | Type | Required | Description |
|---|---|---|---|
| `id` | GUID | Yes | Claim identifier. Must be in status `UNDER_ASSESSMENT`, `ASSESSED` or `PENDING_APPROVAL` |

#### Request body schema

| Field | Type | Required | Rules |
|---|---|---|---|
| `approvedAmount` | number (decimal), nullable | No | Defaults to the latest positive assessment recommendation when omitted or `null`. Must be `> 0`, at most 2 decimal places, and `<= ClaimedAmount`. An officer cannot exceed the latest recommendation; a manager may override it only with a justification. Converted to MYR, the amount must not exceed the officer's `ApprovalLimitMyr` or the manager ceiling `Authorization:ManagerApprovalLimitMyr` (default `1,000,000.00` MYR) |
| `notes` | string, nullable | Conditionally | Optional in the normal case; max 2000 characters. Required when `approvedAmount` is greater than the recommendation (manager override). Stored in the assessment note and activity timeline |

Example request (officer approving at the assessed recommendation):

```http
POST /api/v1/claims/8c9f0000-0000-0000-0000-000000000001/approve HTTP/1.1
Host: localhost:5080
Authorization: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...
Content-Type: application/json

{
  "approvedAmount": 6500.00,
  "notes": "Approved within delegated authority."
}
```

#### Response schema (`200 OK`)

The full `ClaimDetailDto` is defined in §7. Fields that matter for this call:

| Field | Type | Example | Meaning |
|---|---|---|---|
| `id`, `claimNumber` | GUID, string | `8c9f…`, `CLM-2026-ED794F2F` | Claim identity |
| `status` | enum string | `APPROVED` | New status after approval |
| `claimedAmount`, `estimatedReserve`, `approvedAmount`, `totalPaid` | decimal | `18500.00`, `6500.00`, `6500.00`, `0.00` | Local-currency financials; reserve now equals the approved amount |
| `claimedAmountMyr`, `estimatedReserveMyr`, `approvedAmountMyr`, `totalPaidMyr`, `outstandingExposureMyr` | decimal | `18500.00`, `6500.00`, `6500.00`, `0.00`, `6500.00` | MYR reporting values; `OutstandingExposure = max(0, EstimatedReserve − TotalPaid)` |
| `version` | int | `2` | Incremented by the approval; the `ClaimApproved` event carries this version |
| `approvedAt`, `approvedByUserId` | DateTimeOffset, GUID | `2026-12-22T08:12:00+00:00`, `…` | Decision audit fields |
| `assessments[]` | array | one `Approved` row | Latest entry has `decision: "Approved"` and the audit note |
| `activities[]` | array | one `Claim approved` row | Timeline entry with actor, amount and notes |

Abbreviated `200` response:

```json
{
  "id": "8c9f0000-0000-0000-0000-000000000001",
  "claimNumber": "CLM-2026-ED794F2F",
  "claimType": "MOTOR",
  "market": "MY",
  "currency": "MYR",
  "incidentDate": "2026-12-10",
  "description": "Rear-end collision at the Federal Highway exit during heavy rain.",
  "claimedAmount": 18500.00,
  "claimedAmountMyr": 18500.00,
  "estimatedReserve": 6500.00,
  "estimatedReserveMyr": 6500.00,
  "approvedAmount": 6500.00,
  "approvedAmountMyr": 6500.00,
  "totalPaid": 0.00,
  "totalPaidMyr": 0.00,
  "outstandingExposure": 6500.00,
  "outstandingExposureMyr": 6500.00,
  "status": "APPROVED",
  "priority": "MEDIUM",
  "customerId": "11111111-1111-1111-1111-111111111111",
  "customerName": "Aisha Rahman",
  "policyId": "22222222-2222-2222-2222-222222222222",
  "policyNumber": "MY-MOT-2026-001",
  "assignedOfficerId": "44444444-4444-4444-4444-444444444444",
  "assignedOfficerName": "Daniel Lim",
  "createdAt": "2026-12-11T03:15:00+00:00",
  "updatedAt": "2026-12-22T08:12:00+00:00",
  "assignedAt": "2026-12-11T05:00:00+00:00",
  "isOverdue": false,
  "daysOpen": 11,
  "customer": {
    "id": "11111111-1111-1111-1111-111111111111",
    "fullName": "Aisha Rahman",
    "email": "aisha.rahman@example.com",
    "phone": "+60 12-338 4821",
    "market": "MY"
  },
  "policy": {
    "id": "22222222-2222-2222-2222-222222222222",
    "policyNumber": "MY-MOT-2026-001",
    "policyType": "MOTOR",
    "productName": "Chubb Motor Comprehensive",
    "market": "MY",
    "currency": "MYR",
    "riskDescription": "2024 Honda City 1.5 V — registration WXY 4821, Petaling Jaya",
    "coverageLimit": 120000.00,
    "coverageLimitMyr": 120000.00,
    "excess": 1000.00,
    "startDate": "2026-06-23",
    "endDate": "2027-06-23",
    "isActive": true,
    "isCurrentlyActive": true,
    "status": "ACTIVE",
    "claimsCount": 2
  },
  "documents": [],
  "assessments": [
    {
      "id": "66666666-6666-6666-6666-666666666666",
      "assessorName": "Daniel Lim",
      "assessmentNotes": "Approved within delegated authority.",
      "recommendedAmount": 6500.00,
      "decision": "Approved",
      "createdAt": "2026-12-22T08:12:00+00:00"
    }
  ],
  "payments": [],
  "reserveHistory": [],
  "activities": [
    {
      "id": "77777777-7777-7777-7777-777777777777",
      "fromStatus": "PENDING_APPROVAL",
      "toStatus": "APPROVED",
      "action": "Claim approved",
      "notes": "Approved amount: 6,500.00 MYR (6,500.00 MYR). Approved within delegated authority.",
      "performedByName": "Daniel Lim",
      "createdAt": "2026-12-22T08:12:00+00:00"
    }
  ],
  "infoRequestMessage": null,
  "infoRequestedAt": null,
  "customerResponseMessage": null,
  "customerRespondedAt": null,
  "approvedAt": "2026-12-22T08:12:00+00:00",
  "approvedByUserId": "55555555-5555-5555-5555-555555555555",
  "rejectedAt": null,
  "rejectionReason": null,
  "settledAt": null,
  "version": 2
}
```

#### Error cases

All errors use `application/problem+json` (see §3.3). The most relevant cases for this endpoint:

| Status | When it happens | Example `detail` |
|---|---|---|
| `400 Bad Request` | `approvedAmount <= 0`, more than 2 decimals, or greater than `claimedAmount` | `"Approved amount cannot exceed the claimed amount."` |
| `400 Bad Request` | No positive assessment recommendation exists | `"A positive assessment recommendation is required before a claim can be approved."` |
| `400 Bad Request` | Manager overrides the recommendation without `notes` | `"A justification is required when approving above the assessment recommendation."` |
| `400 Bad Request` | `notes` exceeds 2000 characters (or the assembled audit note exceeds it) | `"Approval notes cannot exceed 2000 characters."` |
| `400 Bad Request` | Malformed JSON or wrong type for a field | Validation problem details with an `errors` object |
| `401 Unauthorized` | Missing, malformed, tampered or expired JWT | `"Authentication is required to access this resource."` |
| `403 Forbidden` | Caller is a `CUSTOMER` | `"You do not have permission to access this resource."` |
| `403 Forbidden` | Officer is not the assigned officer | `"Only the assigned claims officer or a claims manager can perform this action."` |
| `403 Forbidden` | Officer's amount exceeds the assessment recommendation | `"Approval amount of 7,000.00 MYR exceeds the assessment recommendation of 6,500.00 MYR. Escalate to a Claims Manager."` |
| `403 Forbidden` | Officer's amount exceeds their delegated MYR limit after FX conversion | `"Approval amount of 50,000.00 MYR exceeds your delegated authority of 25,000.00 MYR. Escalate to a Claims Manager."` |
| `403 Forbidden` | Manager's amount exceeds `Authorization:ManagerApprovalLimitMyr` | `"Approval amount of 1,200,000.00 MYR exceeds the manager approval limit of 1,000,000.00 MYR."` |
| `404 Not Found` | Claim ID does not exist | `"Claim not found."` |
| `409 Conflict` | Claim status is not `UNDER_ASSESSMENT`, `ASSESSED` or `PENDING_APPROVAL` (for example `NEW`, `PENDING_INFORMATION`, `APPROVED`, `REJECTED`, `SETTLED`) | `"Claim must be under assessment or pending approval before it can be approved. Current status: PENDING_INFORMATION."` |
| `409 Conflict` | Another request changed the claim concurrently (`xmin` row version) | `"This claim was modified by another operation. Refresh the claim and try again."` |
| `500 Internal Server Error` | Unexpected failure; logged with a `traceId` returned in the body | `"An unexpected error occurred. Please try again or contact support."` |

Example `403` response (officer above delegated limit):

```json
{
  "type": "about:blank",
  "title": "Forbidden",
  "status": 403,
  "detail": "Approval amount of 50,000.00 MYR exceeds your delegated authority of 25,000.00 MYR. Escalate to a Claims Manager.",
  "instance": "/api/v1/claims/8c9f0000-0000-0000-0000-000000000001/approve",
  "traceId": "0HNN1234567890:00000002"
}
```

#### curl snippet

```bash
BASE="http://localhost:5080/api/v1"

# 1. Sign in as an officer and capture the token (requires jq; alternatively copy accessToken from the JSON response)
TOKEN=$(curl -s -X POST "$BASE/auth/login" \
  -H "Content-Type: application/json" \
  -d '{"email":"daniel.lim@chubb.com","password":"Officer@123"}' | jq -r '.accessToken')

# 2. Find a PENDING_APPROVAL claim assigned to that officer
CLAIM_ID=$(curl -s "$BASE/claims/assigned?status=PENDING_APPROVAL&pageSize=1" \
  -H "Authorization: Bearer $TOKEN" | jq -r '.items[0].id')

# 3. Approve it at the assessed recommendation
curl -i -X POST "$BASE/claims/$CLAIM_ID/approve" \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"approvedAmount": 6500.00, "notes": "Approved within delegated authority."}'
```

Windows PowerShell equivalent:

```powershell
$base = 'http://localhost:5080/api/v1'
$login = Invoke-RestMethod -Method Post -Uri "$base/auth/login" -ContentType 'application/json' `
  -Body '{"email":"daniel.lim@chubb.com","password":"Officer@123"}'
$headers = @{ Authorization = "Bearer $($login.accessToken)" }
$claimId = (Invoke-RestMethod -Uri "$base/claims/assigned?status=PENDING_APPROVAL&pageSize=1" -Headers $headers).items[0].id
$body = @{ approvedAmount = 6500.00; notes = 'Approved within delegated authority.' } | ConvertTo-Json
Invoke-RestMethod -Method Post -Uri "$base/claims/$claimId/approve" -Headers $headers -ContentType 'application/json' -Body $body
```

#### Postman snippet

**Option A — raw HTTP request** (paste into a `.http` file or use as a reference):

```http
POST {{baseUrl}}/claims/{{claimId}}/approve HTTP/1.1
Host: localhost:5080
Authorization: Bearer {{token}}
Content-Type: application/json

{
  "approvedAmount": 6500.00,
  "notes": "Approved within delegated authority."
}
```

**Option B — importable Postman Collection v2.1** (save as `chubb-approve.postman_collection.json`, import into Postman, run `Login` first; it stores `token` automatically, then set `claimId` and run `Approve claim`):

```json
{
  "info": {
    "name": "Chubb Claims — Approve Claim Example",
    "schema": "https://schema.getpostman.com/json/collection/v2.1.0/collection.json"
  },
  "variable": [
    { "key": "baseUrl", "value": "http://localhost:5080/api/v1" },
    { "key": "token", "value": "" },
    { "key": "claimId", "value": "8c9f0000-0000-0000-0000-000000000001" }
  ],
  "item": [
    {
      "name": "Login (officer)",
      "request": {
        "method": "POST",
        "header": [{ "key": "Content-Type", "value": "application/json" }],
        "body": {
          "mode": "raw",
          "raw": "{\"email\":\"daniel.lim@chubb.com\",\"password\":\"Officer@123\"}"
        },
        "url": { "raw": "{{baseUrl}}/auth/login", "host": ["{{baseUrl}}"], "path": ["auth", "login"] }
      },
      "event": [
        {
          "listen": "test",
          "script": {
            "type": "text/javascript",
            "exec": [
              "const body = pm.response.json();",
              "pm.collectionVariables.set('token', body.accessToken);"
            ]
          }
        }
      ]
    },
    {
      "name": "Approve claim",
      "request": {
        "method": "POST",
        "header": [
          { "key": "Content-Type", "value": "application/json" },
          { "key": "Authorization", "value": "Bearer {{token}}" }
        ],
        "body": {
          "mode": "raw",
          "raw": "{\"approvedAmount\":6500.00,\"notes\":\"Approved within delegated authority.\"}"
        },
        "url": {
          "raw": "{{baseUrl}}/claims/{{claimId}}/approve",
          "host": ["{{baseUrl}}"],
          "path": ["claims", "{{claimId}}", "approve"]
        }
      }
    }
  ]
}
```

> **Tip:** the same request can be exercised from Swagger UI (`http://localhost:5080/swagger`) by calling `POST /api/v1/auth/login`, copying `accessToken`, clicking **Authorize**, and then calling `POST /api/v1/claims/{id}/approve`.

---

## 6. Claims Lifecycle and API Workflow

| Step | Caller | API call | Resulting status | Version / outbox |
|---|---|---|---|---|
| 1 | Customer | `POST /claims` | `NEW` | v1, `ClaimSubmitted` |
| 2 | Customer | `POST /claims/{id}/documents` | unchanged | no version change |
| 3 | Manager or officer | `POST /claims/{id}/assign` or `POST /claims/{id}/pickup` | `ASSIGNED` | no version change |
| 4 | Officer/manager | `POST /claims/{id}/assess` | `UNDER_ASSESSMENT` or `PENDING_APPROVAL` | no version change |
| 5 | Officer | `POST /claims/{id}/request-information` | `PENDING_INFORMATION` | no version change |
| 6 | Customer | `POST /claims/{id}/additional-information` | `CUSTOMER_RESPONDS` | no version change |
| 7 | Officer/manager | `POST /claims/{id}/reserve` | unchanged | version +1, `ReserveChanged` |
| 8 | Officer/manager | `POST /claims/{id}/approve` | `APPROVED` | version +1, `ClaimApproved` |
| 9 | Officer/manager | `POST /claims/{id}/settlement` | `SETTLEMENT` | no version change |
| 10 | Officer | `POST /claims/{id}/payments` (partial) | `PAID` | version +1, `PaymentMade` |
| 11 | Officer | `POST /claims/{id}/payments` (final) | `PAID` then `SETTLED` | version +2, `PaymentMade` then `ClaimSettled` |
| Alternative | Officer/manager | `POST /claims/{id}/reject` | `REJECTED` (terminal) | version +1, `ClaimRejected` |

`SUBMITTED` appears in activity history and the status enum; submitted claims are persisted in `NEW`. `REJECTED` and `SETTLED` are terminal. The Exposure Worker consumes the outbox events asynchronously, so exposure endpoints may lag the claim detail briefly.

Typical end-to-end sequence:

1. Customer logs in, lists policies, submits a claim, uploads documents.
2. Manager views `/manager/claims` and assigns the claim, or officer picks it up from `/claims/queue`.
3. Officer opens `/claims/{id}`, reviews documents, assesses and optionally requests information.
4. Customer responds; officer reassesses, sets reserve, approves within authority.
5. Officer begins settlement and records one or more payments.
6. Manager sees the claim in exposure/history after the worker projects it; customer sees final status, payments and documents.

---

## 7. Core Response Schemas

All fields below are implemented; collections are abbreviated with comments.

### `CustomerClaimSummaryDto` / `ClaimSummaryDto`

```json
{
  "id": "8c9f0000-0000-0000-0000-000000000001",
  "claimNumber": "CLM-2026-ED794F2F",
  "claimType": "MOTOR",
  "market": "MY",
  "currency": "MYR",
  "claimedAmount": 6500.00,
  "claimedAmountMyr": 6500.00,
  "approvedAmount": 6500.00,
  "totalPaid": 6500.00,
  "status": "SETTLED",
  "createdAt": "2026-12-21T16:30:00+00:00",
  "updatedAt": "2026-12-21T16:39:00+00:00"
}
```

`CustomerClaimSummaryDto` contains only the customer-safe subset of fields. `ClaimSummaryDto` additionally includes incident date, description, reserve, approved/paid/exposure in both currencies, priority, customer/policy/officer identifiers and names, `IsOverdue`, `DaysOpen`, `AssignedAt`.

### `ClaimDetailDto` (staff)

```json
{
  "id": "8c9f0000-0000-0000-0000-000000000001",
  "claimNumber": "CLM-2026-ED794F2F",
  "status": "SETTLED",
  "priority": "HIGH",
  "estimatedReserve": 6500.00,
  "estimatedReserveMyr": 6500.00,
  "approvedAmount": 6500.00,
  "totalPaid": 6500.00,
  "outstandingExposure": 0.00,
  "outstandingExposureMyr": 0.00,
  "version": 4,
  "customer": { "id": "11111111-1111-1111-1111-111111111111", "fullName": "Aisha Rahman" },
  "policy": { "policyNumber": "POL-MY-MOTOR-0001", "coverageLimit": 120000.00 },
  "documents": [ /* DocumentDto */ ],
  "assessments": [ /* AssessmentDto */ ],
  "payments": [ /* PaymentDto */ ],
  "reserveHistory": [ /* ReserveHistoryDto */ ],
  "activities": [ /* ActivityDto */ ],
  "infoRequestMessage": null,
  "customerResponseMessage": null,
  "approvedAt": "2026-12-21T16:35:00+00:00",
  "approvedByUserId": "55555555-5555-5555-5555-555555555555",
  "settledAt": "2026-12-21T16:39:00+00:00"
}
```

`CustomerClaimDetailDto` extends the customer summary with policy, documents, assessments, payments, activities, information-request fields, decision timestamps and MYR approved/paid amounts; it does **not** include reserve, exposure, reserve history or approver ID.

### Other DTOs

| DTO | Key fields |
|---|---|
| `DocumentDto` | `Id`, `ClaimId`, `FileName`, `ContentType`, `FileSize`, `DocumentType`, `UploadedByName`, `UploadedAt` |
| `AssessmentDto` | `Id`, `AssessorName`, `AssessmentNotes`, `RecommendedAmount`, `Decision`, `CreatedAt` |
| `PaymentDto` | `Id`, `Amount`, `Currency`, `AmountMyr`, `PaymentReference`, `PaymentMethod`, `Notes`, `RecordedByName`, `PaidAt` |
| `ReserveHistoryDto` | `Id`, `PreviousReserve`, `NewReserve`, `Reason`, `ChangedByName`, `ChangedAt` |
| `ActivityDto` | `Id`, `FromStatus`, `ToStatus`, `Action`, `Notes`, `PerformedByName`, `CreatedAt` |
| `OfficerDto` | `Id`, `FullName`, `Email`, `Market`, `ApprovalLimitMyr`, `IsActive` |
| `ExposureHistoryItemDto` | `EventId`, `ClaimId`, `ClaimNumber`, `EventType`, `Version`, `Market`, `ClaimType`, `Status`, `Currency`, four MYR amounts, `OccurredAt`, `ProcessedAt` |

---

## 8. Implementation Notes

- No endpoint performs an external payment, email or notification call; payment recording creates a local `ClaimPayment` row and outbox events.
- `POST /claims/{id}/settlement` is optional: recording a payment from `APPROVED` starts settlement automatically.
- Outbox events are published asynchronously; claim state changes and exposure projections are eventually consistent.
- Query parameters that are not declared on an endpoint are ignored by ASP.NET model binding rather than rejected.
- Money precision is enforced in `ClaimService`; numeric columns are `numeric(18,2)`.
- No database-level `CHECK` constraints duplicate the service validation; invalid states are prevented in application code and covered by the xUnit regression suite.
- The assessment recommendation is binding for officers. Managers may override it only with a non-empty justification and within `Authorization:ManagerApprovalLimitMyr`; every override is audit-trailed. This resolves A-05 in the business testing report.
