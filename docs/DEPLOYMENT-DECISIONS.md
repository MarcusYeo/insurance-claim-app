# Deployment Decisions — JWT Rotation, Managed PostgreSQL, Secret Storage

**Status:** Proposed for production deployment. The MVP currently runs entirely on a local machine with configuration-file secrets; nothing in this document is deployed infrastructure yet.
**Date:** 23 December 2026
**Scope:** Deployment-time decisions for `Chubb.Claims.Api`, `Chubb.Exposure.Worker`, and the two PostgreSQL databases (`chubb_claims`, `chubb_exposure`). Each decision records the options considered, the trade-offs, the chosen approach and its consequences.

> **Reality check.** The current code base is a local MVP: `Jwt:SigningKey` and the database password live in `appsettings.json`, JWTs are signed with one HMAC key for 480 minutes, and both databases run on a workspace-local PostgreSQL cluster on port 5433. The sections below distinguish clearly between **current behaviour** and the **target production design**.

---

## 0. Decision summary

| ID | Decision | Chosen option | Main trade-off accepted |
|---|---|---|---|
| DD-1 | JWT signing-key rotation | Multi-key HMAC key ring with `kid` and overlap window now; move to asymmetric keys or an external identity provider when SSO/federation is required | Small amount of key-management code in exchange for zero-downtime rotation without a new dependency |
| DD-2 | Managed database | Managed PostgreSQL (Azure Database for PostgreSQL Flexible Server; AWS RDS for PostgreSQL if AWS is the cloud standard), two separate instances for claims and exposure | Higher monthly cost than self-hosting; less control over the server in exchange for backups, patching, HA and point-in-time restore |
| DD-3 | Secret storage | Cloud secret manager (Azure Key Vault / AWS Secrets Manager) with workload identity, injected as environment variables at runtime | Platform coupling and a bootstrap identity to manage; no long-lived secrets in the repository or images |
| DD-4 | Runtime topology | API scaled horizontally behind a load balancer; Worker runs as a single active consumer because `claim-events` has one partition; schema changes via expand-and-contract migrations | Worker throughput is bounded by the single partition until the topic is re-partitioned |

---

## 1. DD-1: JWT signing-key rotation strategy

### 1.1 Current behaviour (verified in source)

- `Auth/JwtTokenService.cs` signs every access token with one symmetric key: `Jwt:SigningKey` (HMAC-SHA256).
- `Program.cs` validates issuer, audience, lifetime and signature against that same single key; `ClockSkew` is 30 seconds.
- Tokens expire after `Jwt:ExpiryMinutes = 480` (8 hours). There are no refresh tokens, no revocation list and no key identifier (`kid`) header.
- The repository contains a demo signing key in `Chubb.Claims.Api/appsettings.json`; README §11 marks it as **replace in production**.
- Logout is client-side only (`AuthService.logout()` clears `localStorage`); a copied token remains valid until expiry.

### 1.2 Why rotation matters

A signing key is a bearer credential for every user. If it leaks, anyone can mint a valid token for any role. Rotation limits the exposure window. Rotation must be possible **without logging every user out at once**, which means the API must accept tokens signed by the previous key for at least one token lifetime while issuing new tokens with the new key.

### 1.3 Options considered

| Option | How it works | Pros | Cons | Fit for this project |
|---|---|---|---|---|
| A. Static key (status quo) | One key in config until manually replaced | Zero code | Rotation invalidates all sessions at once or requires downtime; no audit of which key signed a token; leaked key stays valid for up to 8 hours | Not acceptable for production |
| B. Symmetric key ring with `kid` + overlap | API holds active key + previous key(s); new tokens carry `kid`; validator selects the key by `kid`; retire old key after overlap ≥ token lifetime | No new infrastructure; straightforward to implement in `JwtTokenService` / `Program.cs`; zero-downtime rotation; works with the existing HMAC setup | Both keys must be distributed to every API instance; symmetric key still shared between signer and verifier; rotation runbook and secret-manager integration are required | **Chosen for the near term** |
| C. Asymmetric signing (RS256/ES256) + JWKS | API signs with a private key; exposes public keys at `/.well-known/jwks.json`; verifiers fetch by `kid` | Private key never leaves the signing service; easy to add other verifiers; key rollover via JWKS | More moving parts (key generation, JWKS endpoint, caching, clock/rollover handling); overkill while there is one API that both signs and verifies | Good next step if other services must validate tokens |
| D. External identity provider (Entra ID, Auth0, Cognito, Keycloak) | Delegates login, signing, refresh, revocation, MFA to an IdP | Removes credential handling from this app; refresh tokens, MFA, conditional access, audit built in; standard rotation | New dependency and cost; user migration; local demo accounts and seeded passwords must move; API still validates tokens but no longer issues them | Recommended medium-term if the organisation already has an IdP |

### 1.4 Decision

**Adopt option B now** (key ring with `kid` and overlap) as the minimum production bar, because it removes the "rotate = log everyone out" problem with a small, testable change. **Plan option D** when Chubb single sign-on or MFA is required; option C is the fallback if token verification is ever needed by services outside this API.

### 1.5 Target design for option B

Configuration shape (values supplied by the secret manager, never committed):

```json
{
  "Jwt": {
    "Issuer": "Chubb.Claims.Api",
    "Audience": "Chubb.Claims.Client",
    "ExpiryMinutes": 60,
    "ActiveKeyId": "2026-12",
    "Keys": [
      { "Kid": "2026-12", "Key": "<secret-from-key-vault>", "NotAfter": "2027-03-31T00:00:00Z" },
      { "Kid": "2026-09", "Key": "<secret-from-key-vault>", "NotAfter": "2026-12-31T00:00:00Z" }
    ]
  }
}
```

Implementation touchpoints (target state, not yet in the code):

| File | Change |
|---|---|
| `Auth/Options.cs` | Replace the single `SigningKey` with `ActiveKeyId` and a list of key entries (`Kid`, `Key`, `NotAfter`) |
| `Auth/JwtTokenService.cs` | Select the active key, add `kid` to the JWT header, sign with that key; validate `Key` is ≥ 32 bytes |
| `Program.cs` | Build `IssuerSigningKeyResolver` (or a `TokenValidationParameters` key resolver) that maps `kid` → key; reject unknown `kid`; keep issuer/audience/lifetime validation |
| `appsettings.json` | Keep only a clearly labelled development key; production values come from environment variables/secret manager |

Rotation runbook (zero downtime):

1. **Prepare:** generate a new 256-bit+ random key, store it in the secret manager under a new `Kid` (for example `2027-03`). Do not make it active yet.
2. **Deploy verifier support:** roll out API instances that trust both the old and new keys (key ring contains both). Verify every instance has loaded the new key.
3. **Activate:** switch `ActiveKeyId` to the new key and restart/roll instances. New logins receive tokens with the new `kid`; existing tokens with the old `kid` still validate.
4. **Drain:** wait at least the maximum access-token lifetime plus clock skew (with 480-minute tokens: **≥ 8 h 30 min**; with the recommended 60-minute tokens and refresh tokens: ≥ 70 minutes). Monitor `401` rates and the distribution of `kid` values in logs.
5. **Retire:** remove the old key from the key ring and delete it from the secret manager. Any token still signed with it becomes invalid.
6. **Emergency rotation (key compromise):** add the new key, activate it, remove the compromised key immediately and accept that sessions signed with it fail with `401`; force re-login. With the current design this logs out all users at once, which is the correct response to a compromise.

Token lifetime note: an 8-hour access token makes the overlap window long. The production target should shorten access tokens to 15–60 minutes and introduce refresh tokens (or move to an IdP) so the overlap and the blast radius of a leaked token are both small. This is a code change, not a configuration-only change, and is listed as an open item.

### 1.6 Trade-offs accepted and consequences

- **Accepted:** two (or more) valid keys exist during the overlap window. That is the point of zero-downtime rotation, but it means a leaked old key is still accepted until it is retired. Retire promptly and monitor.
- **Accepted:** all API instances must receive the same key ring; a partial rollout that only updates some instances would reject tokens signed with the new key. Deploy the verifier change before activating the new key.
- **Not solved by rotation:** stolen tokens remain valid until expiry. Revocation needs a denylist (by `jti`) or short-lived tokens plus refresh-token rotation, or an IdP.
- **Operational cost:** a documented runbook, secret-manager entries and an alert on `kid` validation failures.

---

## 2. DD-2: Managed PostgreSQL choice

### 2.1 Current behaviour and requirements

- Engine: PostgreSQL 18 (local cluster, port 5433). EF Core 10 + Npgsql 10.0.4.
- Two databases: `chubb_claims` (system of record, includes `jsonb` outbox payloads and the `xmin` optimistic-concurrency column) and `chubb_exposure` (projection written by the Worker, read by the API for manager endpoints).
- Migrations are applied automatically at API/Worker startup (`Database.MigrateAsync()`); tests create isolated databases per run.
- Production needs: ACID transactions, PostgreSQL-compatible SQL (Npgsql, `jsonb`, `xmin`), automated backups and point-in-time restore, high availability/failover, private networking, encryption at rest and in transit, connection pooling, monitoring, and a region close to the APAC users and the API runtime.

### 2.2 Options considered

| Option | Pros | Cons | Fit |
|---|---|---|---|
| A. Self-managed PostgreSQL on a VM or Kubernetes | Full control of version/extensions; lowest licence cost on paper | The team owns patching, backups, PITR, failover, disk growth, replication and security hardening; easy to get wrong; operational toil for a small team | Not recommended for a production claims system with a small team |
| B. Azure Database for PostgreSQL — Flexible Server | Managed backups/PITR, zone-redundant HA, private endpoints, Microsoft Entra integration, same ecosystem as a typical Microsoft-centric enterprise; supports connection pooling (PgBouncer) | Vendor coupling; some extensions/parameters restricted; cost rises with HA and storage; verify PostgreSQL major-version support before go-live | **Recommended when Azure is the cloud standard** |
| C. Amazon RDS for PostgreSQL (or Aurora PostgreSQL) | Mature managed service, Multi-AZ, PITR, IAM auth, read replicas, wide region coverage in APAC | Vendor coupling; Aurora has different cost/feature trade-offs; verify major-version support | **Recommended when AWS is the cloud standard** |
| D. Keep the local cluster / SQLite / SQL Server | No new service | Not durable, not HA, not backed up, not multi-instance; SQL Server would require rewriting provider-specific code (`xmin`, `jsonb`) | Rejected |

### 2.3 Decision

**Use a managed PostgreSQL service that supports the deployed major version.** Primary recommendation: **Azure Database for PostgreSQL Flexible Server** (zone-redundant HA, private endpoint, PITR, Entra authentication for humans, connection pooling). If the organisation's cloud standard is AWS, use **Amazon RDS for PostgreSQL** with Multi-AZ instead; the application changes are limited to the connection string and authentication mode.

**Database layout:** two separate managed instances rather than two databases on one server:

| Instance | Contents | HA / sizing | Why separate |
|---|---|---|---|
| `claims-prod` | `chubb_claims` | Zone-redundant HA, PITR, larger SKU | System of record; must survive an exposure-projection outage |
| `exposure-prod` | `chubb_exposure` | Smaller SKU, PITR; HA optional in phase 1 | Can be rebuilt by replaying Kafka events; isolating it prevents projection load or maintenance from affecting claims writes |

If cost is the constraint for phase 1, one instance with two databases is acceptable, but keep separate connection strings and a migration path to split later. Never put the two logical databases on the same schema.

**Version note:** confirm at procurement time that the chosen managed service supports PostgreSQL 18. If it does not, deploy on the latest supported major version (for example 17) and run the full test suite and migrations against it before cutover; do not assume feature parity for `xmin`/`jsonb` without testing.

### 2.4 Configuration and operational notes

- Connection strings are secrets (see DD-3) and must include `SSL Mode=Require` (or `VerifyFull` with the provider CA). Example shape: `Host=<server>.postgres.database.azure.com;Port=5432;Database=chubb_claims;Username=<app-user>;Password=<from-secret-manager>;SSL Mode=Require`.
- Use a least-privilege application role that owns neither the server nor the `postgres` database; migrations can run under a separate migration role.
- Run EF Core migrations as an explicit deployment step (or one-shot job) before rolling new API/Worker instances, not concurrently from every replica at startup. The current `MigrateAsync()` at startup is fine for local single-instance runs but races when multiple instances start together.
- Use the provider's connection pooler (PgBouncer in transaction mode) for the API; test that Npgsql + EF Core transactions and `xmin` concurrency behave correctly through the pooler. Keep the Worker's connections direct if pooler compatibility is a concern.
- Enable PITR and test a restore into a separate instance at least quarterly. Define an RPO/RTO target (for example RPO ≤ 5 minutes, RTO ≤ 1 hour) and confirm the chosen SKU/backup retention meets it.
- Monitor: connection saturation, CPU/storage, replication lag (if a read replica is added), slow queries, and the outbox backlog query (`SELECT count(*) FROM outbox_events WHERE "PublishedAt" IS NULL`).
- The exposure database can be rebuilt: stop the Worker, truncate `exposures`, `exposure_history`, `processed_events`, reset the consumer group offset to earliest, and restart the Worker to replay `claim-events`. Document this as a recovery procedure; it depends on Kafka retention being longer than the outage.

### 2.5 Trade-offs accepted and consequences

- **Accepted:** higher monthly cost than a self-managed VM, in exchange for automated patching, backups, PITR, HA and a smaller operational surface.
- **Accepted:** vendor coupling. EF Core/Npgsql keeps the application portable between Azure and AWS; the main coupling is connection string, authentication and pooling configuration.
- **Accepted:** a managed service may lag the newest PostgreSQL major version. Pin the tested major version and upgrade deliberately.
- **Accepted:** eventual consistency between the two instances is unchanged; `ExposureReadService` already returns `503` when the projection database is unavailable and claims APIs continue to work.

---

## 3. DD-3: Secret storage

### 3.1 Current behaviour

- `backend/src/Chubb.Claims.Api/appsettings.json` contains the database password `chubb_dev` and a demo JWT signing key (`chubb-apac-claims-mvp-signing-key-change-in-production-2026`).
- `backend/src/Chubb.Exposure.Worker/appsettings.json` contains the same local database credentials.
- Demo users are seeded with known passwords (`Customer@123`, `Officer@123`, `Manager@123`) controlled by `Database:SeedDemoData`.
- README §11 and §14 state these must be replaced/hardened for production. No production secret manager is configured.

### 3.2 Secrets inventory

| Secret | Used by | Current location | Production source |
|---|---|---|---|
| JWT signing keys (active + previous) | API | `Jwt:SigningKey` in appsettings | Secret manager, injected as `Jwt__Keys__0__Key` etc. or loaded via SDK |
| `chubb_claims` connection string / password | API | `ConnectionStrings:ClaimsDb` | Secret manager |
| `chubb_exposure` connection string / password | API + Worker | `ConnectionStrings:ExposureDb` | Secret manager |
| Kafka credentials (SASL/TLS), if broker requires auth | API + Worker | None today (plaintext localhost) | Secret manager |
| Document storage credentials (once moved from local disk to object storage) | API | None today (local filesystem) | Workload identity / managed identity preferred over a key |
| Demo seed passwords | API seeding | Hard-coded in `DbSeeder.cs` | Disabled in production (`Database:SeedDemoData=false`); real users provisioned through an admin process |
| CI/CD deployment credentials | Pipelines | Not present | OIDC federation to the cloud provider; no long-lived cloud keys |

### 3.3 Options considered

| Option | Pros | Cons | Fit |
|---|---|---|---|
| A. Config files / environment variables (current) | Simple; works everywhere | Secrets end up in repositories, images, shell history or CI variables; no audit, no central rotation, easy to leak | Local development only |
| B. Cloud secret manager + workload identity (Azure Key Vault or AWS Secrets Manager) | Central access control and audit; versioned secrets; rotation without redeploy; managed identity avoids bootstrap secrets; standard for production | Cloud coupling; requires identity setup and a small amount of startup code or platform configuration | **Chosen** |
| C. Kubernetes Secrets + CSI driver | Works in Kubernetes; secrets mounted as files or env vars; can sync from a cloud secret manager | Base64 is not encryption; cluster RBAC must be locked down; more moving parts if not already on Kubernetes | Acceptable only if the platform is already Kubernetes with CSI + external secret sync |
| D. HashiCorp Vault | Strong dynamic secrets and leasing; multi-cloud | Extra infrastructure to run and operate; overkill for a single API/Worker pair unless already standard | Not chosen |

### 3.4 Decision

**Use the cloud provider's secret manager with workload identity.** Azure Key Vault if Azure is the platform; AWS Secrets Manager if AWS is the platform. The application receives secrets as environment variables at runtime (the configuration system already maps `__` to `:`), or loads them at startup through the provider SDK using a managed identity. **No production secret is stored in `appsettings*.json`, source control, container images or CI logs.**

Rules:

- Local development keeps clearly labelled demo values in `appsettings.Development.json` only; developers may use .NET user-secrets or environment variables for personal overrides. The committed `appsettings.json` should contain placeholders, not usable credentials.
- The API and Worker run under separate managed identities. Each identity gets read-only access to only the secrets it needs (Worker: exposure DB only; API: claims DB, exposure DB read, JWT keys).
- Secret names are versioned (`jwt-signing-key-2026-12`, `claims-db-password`); rotation is done by adding a new secret version and rolling the deployment. For JWT keys follow the DD-1 overlap procedure.
- Access to the secret manager is audited; alerts fire on unexpected reads or permission changes.
- CI/CD authenticates with OIDC federation to the cloud provider and never stores a long-lived cloud credential.
- Break-glass access is documented, requires two-person approval, and is logged.

### 3.5 Trade-offs accepted and consequences

- **Accepted:** coupling to one cloud's secret manager. A thin configuration indirection keeps the app portable; swapping providers is a deployment change, not a rewrite.
- **Accepted:** startup depends on the secret manager being reachable. The platform injects secrets before the process starts, so a secret-manager outage does not take down a running instance; a cold start during an outage fails fast, which is preferable to starting with stale or default credentials.
- **Accepted:** rotating a secret requires a rolling restart unless the app watches for changes; for the MVP, rolling restarts are acceptable.
- **Not solved:** secrets already present in git history remain there. The production signing key and database password must be new values; assume the demo values are public.

---

## 4. DD-4: Runtime topology and rollout (supporting decision)

- **API:** stateless, deploy two or more replicas behind a load balancer; health check `/health`; read-only filesystem except the document storage mount (or object storage). Session state is in the JWT, so no sticky sessions are needed.
- **Worker:** one active consumer is sufficient while `claim-events` has **one partition**; Kafka assigns the partition to one consumer in the group `chubb-exposure-worker`. To scale consumers, increase partition count first (and note that per-claim ordering relies on the claim ID key and single partition today). Run one replica normally, with a second standby replica for failover; Kafka rebalances on failure.
- **Documents:** local `App_Data/uploads` works for a single API instance only. Before horizontal scaling, move to shared object storage (Azure Blob / S3) behind the existing service boundary; keep the same metadata columns.
- **Kafka:** production needs a replicated cluster (at least 3 brokers), TLS/SASL authentication, topic replication factor ≥ 3 and a retention policy that covers the longest expected Worker outage (because `exposure` can be rebuilt by replay). The local single-broker KRaft setup is for development only.
- **Schema rollout (expand-and-contract):** deploy additive migrations first (new nullable columns/tables), then code that writes and reads them, then a later migration to remove old columns. Never combine a destructive migration with an application release that still uses the old shape.
- **Startup migrations:** move `Database.MigrateAsync()` out of the hot path into a deployment job for multi-instance production, or keep it but guard with a distributed lock. For the MVP local run it stays as is.
- **Observability:** structured logs with `traceId`; alerts on outbox backlog (`outbox_events WHERE "PublishedAt" IS NULL` older than N minutes), publish failures (`Attempts > 0`), consumer lag, projection `LastProcessedAt` staleness, and `503` rates on manager exposure endpoints.

---

## 5. Open items (not implemented in this change)

| Item | Owner | Trigger |
|---|---|---|
| Implement JWT key ring + `kid` (DD-1 option B) | API | Before any shared/production environment |
| Shorten access tokens and add refresh-token rotation (or adopt an IdP) | API + security | Before production go-live |
| Provision managed PostgreSQL instances and test migrations against the chosen major version | Platform | Before production go-live |
| Move secrets to Key Vault / Secrets Manager and remove usable values from committed config | Platform | Before production go-live |
| Move document storage from local disk to object storage | API | Before running more than one API replica |
| Provision replicated Kafka with TLS/SASL | Platform | Before production go-live |
| CI pipeline with build, tests, Angular build and container image scan | Engineering | Next iteration |

*This document is a design decision record, not a description of deployed infrastructure. The only production-readiness change made in the MVP itself is documentation and test/architecture guardrails; runtime secrets and managed services remain local demo values.*
