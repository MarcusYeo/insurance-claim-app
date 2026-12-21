# Chubb APAC Claims Management MVP — Database Design

**Version:** 1.0 · **Date:** 22 December 2026  
**Source of truth:** `ClaimsDbContext`, `ExposureDbContext`, domain entities, EF Core migrations and model snapshot. Column types and nullability below match the initial migrations; runtime verification was performed against the local PostgreSQL 18 cluster.

---

## 1. Database Overview

| Database | Purpose | Writer | Primary readers |
|---|---|---|---|
| `chubb_claims` | System of record for users, policies, claims, documents, assessments, payments, reserve history, activities and the transactional outbox | Claims API | Claims API |
| `chubb_exposure` | Denormalized liability-exposure projection and immutable event history | Exposure Worker | Claims API manager endpoints only |

Connection strings (local development):

```text
Host=localhost;Port=5433;Database=chubb_claims;Username=chubb;Password=chubb_dev
Host=localhost;Port=5433;Database=chubb_exposure;Username=chubb;Password=chubb_dev
```

Migrations are applied at startup: `ClaimsDbContext.Database.MigrateAsync()` in the API and `ExposureDbContext.Database.MigrateAsync()` in the Worker. Both databases contain `__EFMigrationsHistory(MigrationId varchar(150) PK, ProductVersion varchar(32) NOT NULL)`.

### 1.1 Table inventory

`chubb_claims` (11 domain tables + EF history):

`users`, `customers`, `claims_officers`, `policies`, `claims`, `claim_activities`, `claim_assessments`, `claim_documents`, `claim_payments`, `reserve_history`, `outbox_events`, `__EFMigrationsHistory`.

`chubb_exposure` (3 domain tables + EF history):

`exposures`, `exposure_history`, `processed_events`, `__EFMigrationsHistory`.

### 1.2 Type and key conventions

- All primary keys are client-generated `uuid` values.
- Monetary columns are `numeric(18,2)`; EF maps `decimal` with precision 18 and scale 2.
- Timestamps are `timestamp with time zone` (`timestamptz`); calendar dates are `date`.
- Enum values are stored as `varchar` strings via `HasConversion<string>()`.
- `outbox_events.Sequence` is the only identity-generated column (`bigint`, `IdentityByDefaultColumn`).
- No SQL `DEFAULT` clauses are declared in either migration. Application-side initializers supply defaults (listed in §6).
- No SQL `CHECK` constraints are declared; validation is implemented in `ClaimService`.
- `claims.xmin` is a PostgreSQL system column configured as an EF shadow concurrency token (`xid`); it is not created by the migration.

---

## 2. `chubb_claims` Data Dictionary

### 2.1 `users` — authenticated identities

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | User identity, also JWT `sub` / `NameIdentifier` |
| `Email` | `varchar(200)` | No | UNIQUE `IX_users_Email` | Login email, unique case-sensitively in DB; login query lower-cases input |
| `PasswordHash` | `varchar(500)` | No | — | ASP.NET Core Identity password hash |
| `FullName` | `varchar(160)` | No | — | Display name copied into actor/audit fields |
| `Role` | `varchar(40)` | No | — | `CUSTOMER`, `CLAIMS_OFFICER` or `CLAIMS_MANAGER` |
| `IsActive` | `boolean` | No | — | Inactive users cannot log in or call `/auth/me` |
| `CreatedAt` | `timestamptz` | No | — | Account creation time |

### 2.2 `customers` — policyholders

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Customer identity used in JWT `customerId` and claim ownership |
| `UserId` | `uuid` | No | FK → `users.Id`, UNIQUE `IX_customers_UserId`, ON DELETE RESTRICT | One user links to at most one customer |
| `FullName` | `varchar(160)` | No | — | Customer display name |
| `Email` | `varchar(200)` | No | — | Customer contact email |
| `Phone` | `varchar(40)` | No | — | Customer contact phone |
| `Market` | `varchar(8)` | No | `IX_customers_Market` | Market code such as `MY`, `SG`, `ID`, `TH`, `PH`, `VN` |
| `CreatedAt` | `timestamptz` | No | — | Member-since timestamp |

### 2.3 `claims_officers` — claims staff and delegated authority

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Officer identity used in JWT `officerId` |
| `UserId` | `uuid` | No | FK → `users.Id`, UNIQUE `IX_claims_officers_UserId`, ON DELETE RESTRICT | One user links to at most one officer |
| `FullName` | `varchar(160)` | No | — | Officer display name |
| `Email` | `varchar(200)` | No | — | Officer email |
| `Market` | `varchar(16)` | No | — | Office market; seeded officers use `APAC` |
| `ApprovalLimitMyr` | `numeric(18,2)` | No | — | Delegated approval authority expressed in MYR |
| `IsActive` | `boolean` | No | — | Only active officers can log in, be assigned claims or appear in manager lists |
| `CreatedAt` | `timestamptz` | No | — | Record creation time |

### 2.4 `policies` — insurance policies

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Policy identity |
| `PolicyNumber` | `varchar(40)` | No | UNIQUE `IX_policies_PolicyNumber` | Business policy number |
| `CustomerId` | `uuid` | No | FK → `customers.Id`, ON DELETE RESTRICT | Policy owner |
| `PolicyType` | `varchar(20)` | No | composite index `IX_policies_CustomerId_PolicyType` | `MOTOR` or `PROPERTY` |
| `ProductName` | `varchar(160)` | No | — | Product name |
| `Market` | `varchar(8)` | No | `IX_policies_Market` | Market code |
| `Currency` | `varchar(8)` | No | — | Local currency code used in FX conversion |
| `RiskDescription` | `varchar(500)` | No | — | Short risk description |
| `CoverageLimit` | `numeric(18,2)` | No | — | Maximum claimable amount in local currency |
| `Excess` | `numeric(18,2)` | No | — | Stored excess/deductible; not automatically deducted by the API |
| `StartDate` | `date` | No | — | Coverage start |
| `EndDate` | `date` | No | — | Coverage end |
| `IsActive` | `boolean` | No | — | Active flag; submission also checks `CoversIncidentOn(today)` |
| `CreatedAt` | `timestamptz` | No | — | Record creation time |

### 2.5 `claims` — claim system of record

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Claim identity |
| `ClaimNumber` | `varchar(40)` | No | UNIQUE `IX_claims_ClaimNumber` | Display number, generated as `CLM-yyyy-XXXXXXXX` |
| `CustomerId` | `uuid` | No | FK → `customers.Id`, ON DELETE RESTRICT, `IX_claims_CustomerId` | Claimant |
| `PolicyId` | `uuid` | No | FK → `policies.Id`, ON DELETE RESTRICT, `IX_claims_PolicyId` | Policy used for the claim |
| `ClaimType` | `varchar(20)` | No | `IX_claims_ClaimType` | `MOTOR` or `PROPERTY`; must match policy type |
| `Market` | `varchar(8)` | No | `IX_claims_Market` | Copied from policy at submission |
| `Currency` | `varchar(8)` | No | — | Copied from policy at submission |
| `IncidentDate` | `date` | No | — | Must fall inside policy period and not be in the future |
| `Description` | `varchar(4000)` | No | — | Trimmed claim narrative, 10–4000 characters |
| `ClaimedAmount` | `numeric(18,2)` | No | — | Amount claimed in local currency |
| `EstimatedReserve` | `numeric(18,2)` | No | — | Current reserve; set to approved amount on approval |
| `ApprovedAmount` | `numeric(18,2)` | No | — | Approved amount; `0` until approval |
| `TotalPaid` | `numeric(18,2)` | No | — | Sum of recorded payments |
| `Status` | `varchar(40)` | No | `IX_claims_Status`, composite indexes with `AssignedOfficerId` | Current workflow status |
| `Priority` | `varchar(20)` | No | `IX_claims_Priority` | Derived from claimed amount in MYR at submission |
| `AssignedOfficerId` | `uuid` | Yes | FK → `claims_officers.Id`, ON DELETE RESTRICT, composite indexes | Null while queued |
| `AssignedAt` | `timestamptz` | Yes | — | First assignment time |
| `InfoRequestMessage` | `varchar(2000)` | Yes | — | Latest information request text |
| `InfoRequestedAt` | `timestamptz` | Yes | — | Latest information request time |
| `CustomerResponseMessage` | `varchar(4000)` | Yes | — | Customer's latest response |
| `CustomerRespondedAt` | `timestamptz` | Yes | — | Customer response time |
| `ApprovedByUserId` | `uuid` | Yes | — | Approving user ID; no FK configured |
| `ApprovedAt` | `timestamptz` | Yes | — | Approval time |
| `RejectedAt` | `timestamptz` | Yes | — | Rejection time |
| `RejectionReason` | `varchar(2000)` | Yes | — | Rejection reason |
| `SettledAt` | `timestamptz` | Yes | — | Closure time |
| `CreatedAt` | `timestamptz` | No | `IX_claims_CreatedAt` | Submission time |
| `UpdatedAt` | `timestamptz` | No | — | Last modification time; primary sort key for lists |
| `Version` | `integer` | No | — | Event/version counter incremented by reserve, approval, rejection and payments |
| `xmin` | `xid` | System | EF row version | PostgreSQL system column used as optimistic concurrency token; not a migration-created column |

Derived property (not stored): `OutstandingExposure = max(0, EstimatedReserve - TotalPaid)`.

### 2.6 `claim_activities` — workflow audit timeline

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Activity ID |
| `ClaimId` | `uuid` | No | FK → `claims.Id`, ON DELETE CASCADE, `IX_claim_activities_ClaimId` | Owning claim |
| `FromStatus` | `varchar(40)` | Yes | — | Previous status; null at submission |
| `ToStatus` | `varchar(40)` | Yes | — | New status |
| `Action` | `varchar(120)` | No | — | Short action label, e.g. `Claim approved` |
| `Notes` | `varchar(4000)` | Yes | — | Human-readable detail |
| `PerformedByUserId` | `uuid` | Yes | — | Actor user ID; no FK configured |
| `PerformedByName` | `varchar(160)` | No | — | Actor name snapshot, defaults to `System` |
| `CreatedAt` | `timestamptz` | No | — | Activity timestamp |

### 2.7 `claim_assessments` — assessment and decision history

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Assessment ID |
| `ClaimId` | `uuid` | No | FK → `claims.Id`, ON DELETE CASCADE, `IX_claim_assessments_ClaimId` | Owning claim |
| `AssessorUserId` | `uuid` | No | — | Assessor/actor user ID; no FK configured |
| `AssessorName` | `varchar(160)` | No | — | Assessor name snapshot |
| `AssessmentNotes` | `varchar(4000)` | No | — | Notes, information request text, approval notes or rejection reason |
| `RecommendedAmount` | `numeric(18,2)` | Yes | — | Recommended or approved amount; null for information requests |
| `Decision` | `varchar(40)` | No | — | `Assessment`, `SubmittedForApproval`, `InfoRequested`, `Approved`, `Rejected` |
| `CreatedAt` | `timestamptz` | No | — | Assessment timestamp |

### 2.8 `claim_documents` — document metadata

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Document ID |
| `ClaimId` | `uuid` | No | FK → `claims.Id`, ON DELETE CASCADE, `IX_claim_documents_ClaimId` | Owning claim |
| `FileName` | `varchar(260)` | No | — | Sanitized original file name returned on download |
| `StoredName` | `varchar(260)` | No | — | Generated GUID file name under `App_Data/uploads/{ClaimId:N}/` |
| `ContentType` | `varchar(120)` | No | — | Upload content type or `application/octet-stream` |
| `FileSize` | `bigint` | No | — | Uploaded byte count |
| `DocumentType` | `varchar(80)` | No | — | Normalized document type, default `Supporting document` |
| `UploadedByUserId` | `uuid` | No | — | Uploader user ID; no FK configured |
| `UploadedByName` | `varchar(160)` | No | — | Uploader name snapshot |
| `UploadedAt` | `timestamptz` | No | — | Upload timestamp |

### 2.9 `claim_payments` — payment records

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Payment ID |
| `ClaimId` | `uuid` | No | FK → `claims.Id`, ON DELETE CASCADE, `IX_claim_payments_ClaimId` | Owning claim |
| `Amount` | `numeric(18,2)` | No | — | Payment amount in claim currency |
| `Currency` | `varchar(8)` | No | — | Claim currency snapshot |
| `PaymentReference` | `varchar(80)` | No | UNIQUE `IX_claim_payments_PaymentReference` | Globally unique payment reference |
| `PaymentMethod` | `varchar(60)` | No | — | Defaults to `Bank transfer` |
| `Notes` | `varchar(1000)` | Yes | — | Optional payment notes |
| `RecordedByUserId` | `uuid` | No | — | Recording officer user ID; no FK configured |
| `RecordedByName` | `varchar(160)` | No | — | Recording officer name snapshot |
| `PaidAt` | `timestamptz` | No | — | Payment timestamp |
| `CreatedAt` | `timestamptz` | No | — | Row creation timestamp, set to the same value as `PaidAt` by the service |

### 2.10 `reserve_history` — reserve change audit

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | History row ID |
| `ClaimId` | `uuid` | No | FK → `claims.Id`, ON DELETE CASCADE, `IX_reserve_history_ClaimId` | Owning claim |
| `PreviousReserve` | `numeric(18,2)` | No | — | Reserve before change |
| `NewReserve` | `numeric(18,2)` | No | — | Reserve after change |
| `Reason` | `varchar(1000)` | No | — | Mandatory change reason, 3–1000 characters |
| `ChangedByUserId` | `uuid` | No | — | Actor user ID; no FK configured |
| `ChangedByName` | `varchar(160)` | No | — | Actor name snapshot |
| `ChangedAt` | `timestamptz` | No | — | Change timestamp |

### 2.11 `outbox_events` — transactional outbox

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `Id` | `uuid` | No | PK | Event ID; also used as Kafka message payload `EventId` |
| `Sequence` | `bigint` | No | UNIQUE `IX_outbox_events_Sequence`, identity by default | Strictly increasing publish order |
| `EventType` | `varchar(40)` | No | — | One of the six implemented event types |
| `AggregateId` | `uuid` | No | `IX_outbox_events_AggregateId` | Claim ID; no FK configured |
| `Payload` | `jsonb` | No | — | Serialized `ClaimEventPayload` financial snapshot |
| `OccurredAt` | `timestamptz` | No | — | Business event time |
| `PublishedAt` | `timestamptz` | Yes | `IX_outbox_events_PublishedAt_NextAttemptAt` | Null until Kafka acknowledges |
| `Attempts` | `integer` | No | — | Publish attempt counter |
| `NextAttemptAt` | `timestamptz` | No | composite index | Earliest allowed retry time |
| `LastError` | `varchar(2000)` | Yes | — | Truncated last publish error |

### 2.12 `__EFMigrationsHistory`

| Column | PostgreSQL type | Null | Key | Description |
|---|---|---|---|---|
| `MigrationId` | `varchar(150)` | No | PK | Migration identifier |
| `ProductVersion` | `varchar(32)` | No | — | EF Core version that applied the migration |

---

## 3. `chubb_exposure` Data Dictionary

### 3.1 `exposures` — latest projection per claim

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `ClaimId` | `uuid` | No | PK | Claim identity copied from the event; no FK to `chubb_claims` |
| `ClaimNumber` | `varchar(40)` | No | — | Display claim number from latest event |
| `Version` | `integer` | No | — | Version of the snapshot currently applied |
| `Market` | `varchar(8)` | No | `IX_exposures_Market` | Market code |
| `ClaimType` | `varchar(20)` | No | `IX_exposures_ClaimType` | `MOTOR` or `PROPERTY` |
| `Status` | `varchar(40)` | No | `IX_exposures_Status` | Status from the event snapshot |
| `Currency` | `varchar(8)` | No | — | Original claim currency |
| `ClaimedAmount` | `numeric(18,2)` | No | — | Claimed amount in original currency |
| `EstimatedReserve` | `numeric(18,2)` | No | — | Reserve in original currency |
| `ApprovedAmount` | `numeric(18,2)` | No | — | Approved amount in original currency |
| `TotalPaid` | `numeric(18,2)` | No | — | Paid amount in original currency |
| `OutstandingExposure` | `numeric(18,2)` | No | — | `max(0, reserve - paid)` in original currency |
| `ClaimedAmountMyr` | `numeric(18,2)` | No | — | Claimed amount converted to MYR |
| `EstimatedReserveMyr` | `numeric(18,2)` | No | — | Reserve converted to MYR |
| `ApprovedAmountMyr` | `numeric(18,2)` | No | — | Approved amount converted to MYR |
| `TotalPaidMyr` | `numeric(18,2)` | No | — | Paid amount converted to MYR |
| `OutstandingExposureMyr` | `numeric(18,2)` | No | `IX_exposures_OutstandingExposureMyr` | Outstanding exposure converted to MYR; used for ranking |
| `FirstEventAt` | `timestamptz` | No | — | Occurrence time of the first applied event |
| `LastEventAt` | `timestamptz` | No | — | Occurrence time of the latest applied event |
| `LastProcessedAt` | `timestamptz` | No | `IX_exposures_LastProcessedAt` | Last projection write time; drives `LastUpdatedAt` in APIs |

### 3.2 `exposure_history` — immutable event snapshots

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `EventId` | `uuid` | No | PK | Unique Kafka event ID |
| `ClaimId` | `uuid` | No | `IX_exposure_history_ClaimId` | Claim identity; no FK |
| `ClaimNumber` | `varchar(40)` | No | — | Claim display number |
| `EventType` | `varchar(40)` | No | `IX_exposure_history_EventType` | Source event type |
| `Version` | `integer` | No | — | Claim version carried by the event |
| `Market` | `varchar(8)` | No | `IX_exposure_history_Market` | Market code |
| `ClaimType` | `varchar(20)` | No | — | Claim type |
| `Status` | `varchar(40)` | No | — | Status snapshot |
| `Currency` | `varchar(8)` | No | — | Original currency |
| `ClaimedAmount` | `numeric(18,2)` | No | — | Claimed amount in original currency |
| `EstimatedReserve` | `numeric(18,2)` | No | — | Reserve in original currency |
| `ApprovedAmount` | `numeric(18,2)` | No | — | Approved amount in original currency |
| `TotalPaid` | `numeric(18,2)` | No | — | Paid amount in original currency |
| `OutstandingExposure` | `numeric(18,2)` | No | — | Outstanding exposure in original currency |
| `ClaimedAmountMyr` | `numeric(18,2)` | No | — | Claimed amount converted to MYR |
| `EstimatedReserveMyr` | `numeric(18,2)` | No | — | Reserve converted to MYR |
| `ApprovedAmountMyr` | `numeric(18,2)` | No | — | Approved amount converted to MYR |
| `TotalPaidMyr` | `numeric(18,2)` | No | — | Paid amount converted to MYR |
| `OutstandingExposureMyr` | `numeric(18,2)` | No | — | Outstanding exposure converted to MYR |
| `OccurredAt` | `timestamptz` | No | `IX_exposure_history_OccurredAt` | Business event time; trend window key |
| `ProcessedAt` | `timestamptz` | No | `IX_exposure_history_ProcessedAt` | Worker processing time; event ordering tie-break |

### 3.3 `processed_events` — idempotency ledger

| Column | PostgreSQL type | Null | Key / index | Description |
|---|---|---|---|---|
| `EventId` | `uuid` | No | PK | Event ID; duplicate delivery is ignored |
| `ClaimId` | `uuid` | No | `IX_processed_events_ClaimId` | Claim identity; no FK |
| `EventType` | `varchar(40)` | No | — | Source event type |
| `ProcessedAt` | `timestamptz` | No | `IX_processed_events_ProcessedAt` | Processing timestamp |

### 3.4 `__EFMigrationsHistory`

Same structure as in `chubb_claims`: `MigrationId varchar(150) PK`, `ProductVersion varchar(32) NOT NULL`.

---

## 4. Relationships and Cardinality

### 4.1 Foreign keys in `chubb_claims`

| FK name | Child column | Parent | Optional | Delete behaviour |
|---|---|---|---|---|
| `FK_customers_users_UserId` | `customers.UserId` | `users.Id` | No | Restrict |
| `FK_claims_officers_users_UserId` | `claims_officers.UserId` | `users.Id` | No | Restrict |
| `FK_policies_customers_CustomerId` | `policies.CustomerId` | `customers.Id` | No | Restrict |
| `FK_claims_customers_CustomerId` | `claims.CustomerId` | `customers.Id` | No | Restrict |
| `FK_claims_policies_PolicyId` | `claims.PolicyId` | `policies.Id` | No | Restrict |
| `FK_claims_claims_officers_AssignedOfficerId` | `claims.AssignedOfficerId` | `claims_officers.Id` | Yes | Restrict |
| `FK_claim_activities_claims_ClaimId` | `claim_activities.ClaimId` | `claims.Id` | No | Cascade |
| `FK_claim_assessments_claims_ClaimId` | `claim_assessments.ClaimId` | `claims.Id` | No | Cascade |
| `FK_claim_documents_claims_ClaimId` | `claim_documents.ClaimId` | `claims.Id` | No | Cascade |
| `FK_claim_payments_claims_ClaimId` | `claim_payments.ClaimId` | `claims.Id` | No | Cascade |
| `FK_reserve_history_claims_ClaimId` | `reserve_history.ClaimId` | `claims.Id` | No | Cascade |

No FK is configured for user-reference columns that are stored only as audit snapshots: `claims.ApprovedByUserId`, `claim_activities.PerformedByUserId`, `claim_assessments.AssessorUserId`, `claim_documents.UploadedByUserId`, `claim_payments.RecordedByUserId`, `reserve_history.ChangedByUserId`. `outbox_events.AggregateId` also has no FK.

`chubb_exposure` defines **no foreign keys**; its `ClaimId`/`EventId` values are logical references to the claims domain across the Kafka boundary.

### 4.2 Claims database ER diagram

```mermaid
erDiagram
    USERS ||--o| CUSTOMERS : "one user to one customer"
    USERS ||--o| CLAIMS_OFFICERS : "one user to one officer"
    CUSTOMERS ||--o{ POLICIES : "owns"
    CUSTOMERS ||--o{ CLAIMS : "claimant"
    POLICIES ||--o{ CLAIMS : "basis for"
    CLAIMS_OFFICERS |o--o{ CLAIMS : "assigned claims"
    CLAIMS ||--o{ CLAIM_ACTIVITIES : "timeline"
    CLAIMS ||--o{ CLAIM_ASSESSMENTS : "assessments"
    CLAIMS ||--o{ CLAIM_DOCUMENTS : "documents"
    CLAIMS ||--o{ CLAIM_PAYMENTS : "payments"
    CLAIMS ||--o{ RESERVE_HISTORY : "reserve changes"
    CLAIMS |o..o{ OUTBOX_EVENTS : "logical AggregateId - no FK"

    USERS {
        uuid Id PK
        varchar_200 Email UK
        varchar_500 PasswordHash
        varchar_160 FullName
        varchar_40 Role
        boolean IsActive
        timestamptz CreatedAt
    }
    CUSTOMERS {
        uuid Id PK
        uuid UserId FK
        varchar_160 FullName
        varchar_200 Email
        varchar_40 Phone
        varchar_8 Market
        timestamptz CreatedAt
    }
    CLAIMS_OFFICERS {
        uuid Id PK
        uuid UserId FK
        varchar_160 FullName
        varchar_200 Email
        varchar_16 Market
        numeric_18_2 ApprovalLimitMyr
        boolean IsActive
        timestamptz CreatedAt
    }
    POLICIES {
        uuid Id PK
        varchar_40 PolicyNumber UK
        uuid CustomerId FK
        varchar_20 PolicyType
        varchar_160 ProductName
        varchar_8 Market
        varchar_8 Currency
        varchar_500 RiskDescription
        numeric_18_2 CoverageLimit
        numeric_18_2 Excess
        date StartDate
        date EndDate
        boolean IsActive
        timestamptz CreatedAt
    }
    CLAIMS {
        uuid Id PK
        varchar_40 ClaimNumber UK
        uuid CustomerId FK
        uuid PolicyId FK
        varchar_20 ClaimType
        varchar_8 Market
        varchar_8 Currency
        date IncidentDate
        varchar_4000 Description
        numeric_18_2 ClaimedAmount
        numeric_18_2 EstimatedReserve
        numeric_18_2 ApprovedAmount
        numeric_18_2 TotalPaid
        varchar_40 Status
        varchar_20 Priority
        uuid AssignedOfficerId FK
        timestamptz AssignedAt
        varchar_2000 InfoRequestMessage
        timestamptz InfoRequestedAt
        varchar_4000 CustomerResponseMessage
        timestamptz CustomerRespondedAt
        uuid ApprovedByUserId
        timestamptz ApprovedAt
        timestamptz RejectedAt
        varchar_2000 RejectionReason
        timestamptz SettledAt
        timestamptz CreatedAt
        timestamptz UpdatedAt
        integer Version
        xid xmin
    }
    CLAIM_ACTIVITIES {
        uuid Id PK
        uuid ClaimId FK
        varchar_40 FromStatus
        varchar_40 ToStatus
        varchar_120 Action
        varchar_4000 Notes
        uuid PerformedByUserId
        varchar_160 PerformedByName
        timestamptz CreatedAt
    }
    CLAIM_ASSESSMENTS {
        uuid Id PK
        uuid ClaimId FK
        uuid AssessorUserId
        varchar_160 AssessorName
        varchar_4000 AssessmentNotes
        numeric_18_2 RecommendedAmount
        varchar_40 Decision
        timestamptz CreatedAt
    }
    CLAIM_DOCUMENTS {
        uuid Id PK
        uuid ClaimId FK
        varchar_260 FileName
        varchar_260 StoredName
        varchar_120 ContentType
        bigint FileSize
        varchar_80 DocumentType
        uuid UploadedByUserId
        varchar_160 UploadedByName
        timestamptz UploadedAt
    }
    CLAIM_PAYMENTS {
        uuid Id PK
        uuid ClaimId FK
        numeric_18_2 Amount
        varchar_8 Currency
        varchar_80 PaymentReference UK
        varchar_60 PaymentMethod
        varchar_1000 Notes
        uuid RecordedByUserId
        varchar_160 RecordedByName
        timestamptz PaidAt
        timestamptz CreatedAt
    }
    RESERVE_HISTORY {
        uuid Id PK
        uuid ClaimId FK
        numeric_18_2 PreviousReserve
        numeric_18_2 NewReserve
        varchar_1000 Reason
        uuid ChangedByUserId
        varchar_160 ChangedByName
        timestamptz ChangedAt
    }
    OUTBOX_EVENTS {
        uuid Id PK
        bigint Sequence UK
        varchar_40 EventType
        uuid AggregateId
        jsonb Payload
        timestamptz OccurredAt
        timestamptz PublishedAt
        integer Attempts
        timestamptz NextAttemptAt
        varchar_2000 LastError
    }
```

### 4.3 Exposure database ER diagram

```mermaid
erDiagram
    EXPOSURES ||..o{ EXPOSURE_HISTORY : "logical ClaimId - no FK"
    PROCESSED_EVENTS }o..o{ EXPOSURE_HISTORY : "logical EventId - no FK"

    EXPOSURES {
        uuid ClaimId PK
        varchar_40 ClaimNumber
        integer Version
        varchar_8 Market
        varchar_20 ClaimType
        varchar_40 Status
        varchar_8 Currency
        numeric_18_2 ClaimedAmount
        numeric_18_2 EstimatedReserve
        numeric_18_2 ApprovedAmount
        numeric_18_2 TotalPaid
        numeric_18_2 OutstandingExposure
        numeric_18_2 ClaimedAmountMyr
        numeric_18_2 EstimatedReserveMyr
        numeric_18_2 ApprovedAmountMyr
        numeric_18_2 TotalPaidMyr
        numeric_18_2 OutstandingExposureMyr
        timestamptz FirstEventAt
        timestamptz LastEventAt
        timestamptz LastProcessedAt
    }
    EXPOSURE_HISTORY {
        uuid EventId PK
        uuid ClaimId
        varchar_40 ClaimNumber
        varchar_40 EventType
        integer Version
        varchar_8 Market
        varchar_20 ClaimType
        varchar_40 Status
        varchar_8 Currency
        numeric_18_2 ClaimedAmount
        numeric_18_2 EstimatedReserve
        numeric_18_2 ApprovedAmount
        numeric_18_2 TotalPaid
        numeric_18_2 OutstandingExposure
        numeric_18_2 ClaimedAmountMyr
        numeric_18_2 EstimatedReserveMyr
        numeric_18_2 ApprovedAmountMyr
        numeric_18_2 TotalPaidMyr
        numeric_18_2 OutstandingExposureMyr
        timestamptz OccurredAt
        timestamptz ProcessedAt
    }
    PROCESSED_EVENTS {
        uuid EventId PK
        uuid ClaimId
        varchar_40 EventType
        timestamptz ProcessedAt
    }
```

---

## 5. Indexes

### 5.1 `chubb_claims`

| Index | Table | Columns | Unique |
|---|---|---|---|
| `IX_users_Email` | `users` | `Email` | Yes |
| `IX_customers_UserId` | `customers` | `UserId` | Yes |
| `IX_customers_Market` | `customers` | `Market` | No |
| `IX_claims_officers_UserId` | `claims_officers` | `UserId` | Yes |
| `IX_policies_PolicyNumber` | `policies` | `PolicyNumber` | Yes |
| `IX_policies_CustomerId_PolicyType` | `policies` | `CustomerId`, `PolicyType` | No |
| `IX_policies_Market` | `policies` | `Market` | No |
| `IX_claims_ClaimNumber` | `claims` | `ClaimNumber` | Yes |
| `IX_claims_CustomerId` | `claims` | `CustomerId` | No |
| `IX_claims_PolicyId` | `claims` | `PolicyId` | No |
| `IX_claims_Status` | `claims` | `Status` | No |
| `IX_claims_Market` | `claims` | `Market` | No |
| `IX_claims_ClaimType` | `claims` | `ClaimType` | No |
| `IX_claims_Priority` | `claims` | `Priority` | No |
| `IX_claims_CreatedAt` | `claims` | `CreatedAt` | No |
| `IX_claims_AssignedOfficerId_Status` | `claims` | `AssignedOfficerId`, `Status` | No |
| `IX_claims_Status_AssignedOfficerId` | `claims` | `Status`, `AssignedOfficerId` | No |
| `IX_claim_activities_ClaimId` | `claim_activities` | `ClaimId` | No |
| `IX_claim_assessments_ClaimId` | `claim_assessments` | `ClaimId` | No |
| `IX_claim_documents_ClaimId` | `claim_documents` | `ClaimId` | No |
| `IX_claim_payments_ClaimId` | `claim_payments` | `ClaimId` | No |
| `IX_claim_payments_PaymentReference` | `claim_payments` | `PaymentReference` | Yes |
| `IX_reserve_history_ClaimId` | `reserve_history` | `ClaimId` | No |
| `IX_outbox_events_Sequence` | `outbox_events` | `Sequence` | Yes |
| `IX_outbox_events_PublishedAt_NextAttemptAt` | `outbox_events` | `PublishedAt`, `NextAttemptAt` | No |
| `IX_outbox_events_AggregateId` | `outbox_events` | `AggregateId` | No |

### 5.2 `chubb_exposure`

| Index | Table | Columns | Unique |
|---|---|---|---|
| `IX_exposures_Market` | `exposures` | `Market` | No |
| `IX_exposures_ClaimType` | `exposures` | `ClaimType` | No |
| `IX_exposures_Status` | `exposures` | `Status` | No |
| `IX_exposures_OutstandingExposureMyr` | `exposures` | `OutstandingExposureMyr` | No |
| `IX_exposures_LastProcessedAt` | `exposures` | `LastProcessedAt` | No |
| `IX_exposure_history_ClaimId` | `exposure_history` | `ClaimId` | No |
| `IX_exposure_history_OccurredAt` | `exposure_history` | `OccurredAt` | No |
| `IX_exposure_history_ProcessedAt` | `exposure_history` | `ProcessedAt` | No |
| `IX_exposure_history_Market` | `exposure_history` | `Market` | No |
| `IX_exposure_history_EventType` | `exposure_history` | `EventType` | No |
| `IX_processed_events_ClaimId` | `processed_events` | `ClaimId` | No |
| `IX_processed_events_ProcessedAt` | `processed_events` | `ProcessedAt` | No |

Primary keys supply the remaining unique constraints.

---

## 6. Constraints, Defaults and Application-Side Rules

### 6.1 Database-level constraints

- Primary keys on every table as listed in §4.
- Foreign keys with `RESTRICT` for master data and `CASCADE` from claims to their child tables.
- Unique indexes for emails, policy number, claim number, payment reference, officer/customer user links and outbox sequence.
- `outbox_events.Sequence` is an identity-generated `bigint`.
- Columns are `NOT NULL` unless marked nullable in §2/§3.
- No SQL `CHECK` constraints exist in the migrations.

### 6.2 Application-side defaults

These values come from C# property initializers or service code, not database `DEFAULT` clauses:

| Entity | Field | Default |
|---|---|---|
| `User` | `IsActive` | `true` |
| `Customer` | `Market` | `"MY"` |
| `ClaimsOfficer` | `Market`, `IsActive` | `"APAC"`, `true` |
| `Policy` | `Market`, `Currency`, `IsActive` | `"MY"`, `"MYR"`, `true` |
| `Claim` | `Status`, `Priority`, `Version` | `SUBMITTED`, `MEDIUM`, `1` — submission explicitly sets `NEW` |
| `ClaimDocument` | `ContentType`, `DocumentType` | `application/octet-stream`, `Supporting document` |
| `ClaimAssessment` | `Decision` | `Assessment` |
| `ClaimPayment` | `Currency`, `PaymentMethod` | `MYR`, `Bank transfer` |
| `ClaimActivity` | `PerformedByName` | `System` |

All GUID IDs are generated by .NET before insert.

---

## 7. Transaction Boundaries

| Operation | Transaction scope | Writes |
|---|---|---|
| Claim submission | Single `chubb_claims` transaction via one `SaveChangesAsync` | Claim, two activities (SUBMITTED→NEW), one `ClaimSubmitted` outbox event |
| Document upload | Single save | Document metadata, activity, `Claim.UpdatedAt`; file bytes written to filesystem before DB save |
| Customer information response | Single save | Claim fields, activity |
| Pickup | Explicit transaction | Conditional `ExecuteUpdateAsync` of claim, then activity insert |
| Assignment | Single save | Claim assignment fields, activity |
| Assessment / information request | Single save | Assessment row, activity, claim status |
| Reserve change | Single save | Claim version + reserve, reserve history, activity, `ReserveChanged` outbox event |
| Approval | Single save | Claim approval fields/version, assessment row, activity, `ClaimApproved` outbox event |
| Rejection | Single save | Claim rejection fields/version, assessment row, activity, `ClaimRejected` outbox event |
| Begin settlement | Single save | Claim status + activity |
| Partial payment | Single save | Claim total/version/status `PAID`, payment row, activity, `PaymentMade` event |
| Final payment | Explicit transaction with two ordered saves | Save 1: payment/claim `PAID` + `PaymentMade` event; Save 2: claim `SETTLED`, version +1, activity + `ClaimSettled` event; then commit |
| Outbox publish | Per-row save inside claims DB | Publish attempt state; Kafka publish occurs before `PublishedAt` is set |
| Exposure processing | Single `chubb_exposure` transaction | Upsert `exposures`, append `exposure_history` and `processed_events`; Kafka offset committed after commit |

There is no distributed transaction across `chubb_claims` and `chubb_exposure`. The outbox provides the durable hand-off.

---

## 8. Claims Data Lifecycle

| Stage | Persisted status | Version effect | Outbox event | Key column changes |
|---|---|---:|---|---|
| Submit | `NEW` | v1 | `ClaimSubmitted` | Claim, activity, claimed amount, priority |
| Pick up / assign | `ASSIGNED` | none | none | `AssignedOfficerId`, `AssignedAt`, `UpdatedAt` |
| Assess | `UNDER_ASSESSMENT` | none | none | `claim_assessments`, status |
| Submit for approval | `PENDING_APPROVAL` | none | none | Assessment with `SubmittedForApproval` |
| Request information | `PENDING_INFORMATION` | none | none | Info request fields, assessment `InfoRequested`, response fields cleared |
| Customer responds | `CUSTOMER_RESPONDS` | none | none | Customer response fields |
| Change reserve | unchanged | +1 | `ReserveChanged` | `EstimatedReserve`, `reserve_history` |
| Approve | `APPROVED` | +1 | `ClaimApproved` | `ApprovedAmount`, `EstimatedReserve`, approver fields |
| Reject | `REJECTED` (terminal) | +1 | `ClaimRejected` | Reserve/approved = 0, rejection fields |
| Begin settlement | `SETTLEMENT` | none | none | Status only |
| Partial payment | `PAID` | +1 | `PaymentMade` | `TotalPaid`, `claim_payments` |
| Final payment | `SETTLED` (terminal) | +2 total | `PaymentMade` then `ClaimSettled` | `TotalPaid`, payment row, `SettledAt` |

`SUBMITTED` exists in the enum and in `claim_activities`; customer-submitted claims are persisted as `NEW`. `ClaimNumber` and IDs are immutable after creation.

---

## 9. Exposure Projection and History Processing

1. `KafkaConsumerService` reads a `ClaimEventPayload` from `claim-events`.
2. `ExposureProcessor` rejects invalid identifiers, non-positive version, blank status/market/type, negative financial values and unsupported currency before opening a transaction. Invalid messages are logged and committed as discarded.
3. Inside one `chubb_exposure` transaction:
   - an existing `processed_events.EventId` causes an immediate skip;
   - a snapshot with version `<=` the current `exposures.Version` is recorded as processed but not applied;
   - otherwise all five local-currency amounts are converted to MYR, `exposures` is upserted, one `exposure_history` row and one `processed_events` row are inserted, and the transaction commits.
4. Only after a successful commit (or deliberate discard) is the Kafka offset committed.
5. Manager APIs read `exposures` for current totals and `exposure_history` for trend/events. Trend points carry forward each claim's latest snapshot up to the end of each day.
6. `chubb_exposure` has no FK to `chubb_claims`; referential consistency is maintained by the event stream and idempotency ledger rather than database constraints.

---

## 10. Documentation Notes and Gaps

- The projection is eventually consistent with `chubb_claims`; a brief lag between claim updates and manager exposure is expected.
- `exposures.ClaimNumber` is not unique; `ClaimId` is the only key.
- `Policy.Excess` is stored and exposed in DTOs but is not deducted from claim settlements by any service.
- No retention/archival policy is implemented for `exposure_history`, `claim_activities` or `outbox_events`.
- No database-level check constraints enforce positive amounts, valid enums or non-negative exposure; those rules live in `ClaimService` and `ExposureProcessor`.
- Cross-database joins are not used; manager aggregations that need projection data call `ExposureReadService` and combine results in memory.
