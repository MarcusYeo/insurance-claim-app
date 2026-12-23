# Resilience and Failure Handling

**Date:** 23 December 2026
**Scope:** How the Claims API, the transactional outbox, Kafka, and the Exposure Worker behave when a dependency fails or an event is duplicated, stale or invalid. Every behaviour described here is implemented in the current source and covered by the xUnit suite; residual risks and operational runbooks are called out explicitly.

---

## 1. Summary

| # | Failure scenario | User-visible effect | Built-in mitigation | Residual risk |
|---|---|---|---|---|
| 1 | Kafka broker down while the API publishes | Claims API keeps working; manager exposure figures lag | Transactional outbox + background publisher retry with exponential backoff; claims are never blocked by Kafka | Outbox table grows; no alerting or dead-letter topic in the MVP |
| 2 | Kafka broker down or Worker stopped while consuming | Manager exposure figures lag | Consumer loop retries every 3 s; offsets are committed only after the projection commits | Single partition means one stuck message pauses all projections |
| 3 | Duplicate event delivered (at-least-once, ack lost, publisher retry) | None | `processed_events` ledger keyed by `EventId`; duplicates are skipped and committed | If the idempotency check regresses, duplicates could double-apply; covered by regression tests |
| 4 | Stale / out-of-order version arrives after a newer snapshot | None (newer snapshot kept) | `payload.Version <= existing.Version` is recorded as processed but not applied | Non-financial status changes (assignment, assessment, settlement start) are not projected until the next financial event |
| 5 | Invalid or poison event payload | One event is discarded; other claims unaffected | `ExposureProcessor` validates; `InvalidClaimEventException` is logged and the offset is committed | No dead-letter topic, so the discarded event is not replayable from Kafka |
| 6 | Exposure projection database unavailable | Manager exposure/history and manager dashboard return `503`; customer and officer APIs keep working | `ExposureReadService` maps connection failures to `503`; Worker retries without committing its offset | Manager dashboard mixes claims data with exposure and fails as a whole while the projection is down |
| 7 | Concurrent edits to the same claim / duplicate payment reference / simultaneous pickup | Losing request gets `409 Conflict` | PostgreSQL `xmin` optimistic concurrency, atomic conditional `ExecuteUpdate` for pickup, unique payment-reference index | Client must refresh and retry; no automatic merge |

---

## 2. Scenario 1 — Kafka broker is down when the API publishes

### What happens

1. A business action (submit, reserve change, approval, rejection, payment, settlement) commits the claim change **and** an `outbox_events` row in one `chubb_claims` transaction (`ClaimService` + `OutboxFactory`). Kafka is not called inside that transaction, so the HTTP request succeeds even if Kafka is down.
2. `OutboxPublisherHostedService` loops every `Outbox:PollIntervalMs` (default 1000 ms). On the first cycle it calls `KafkaEventPublisher.EnsureTopicAsync`; if the broker is unreachable that call throws and the hosted service logs a warning and retries after the poll interval. No outbox rows are lost.
3. `OutboxPublisher.PublishPendingAsync` selects up to `Outbox:BatchSize` (25) rows where `PublishedAt IS NULL AND NextAttemptAt <= now`, ordered by `Sequence`. When `KafkaEventPublisher.PublishAsync` throws (connection refused, timeout, `PersistenceStatus.NotPersisted`), the catch block:
   - increments `Attempts`, stores `LastError` (truncated to 2000 chars) and sets `NextAttemptAt` for the failed row **and every remaining row in the batch** (a broker outage affects them all);
   - computes `delaySeconds = min(MaxRetryDelaySeconds, 2^min(attempts, 5))` — 2, 4, 8, 16, 32 capped at 30 seconds by default;
   - saves and breaks out of the batch, preserving `Sequence` order for the next attempt.
4. While the broker is down, the API continues to serve all claim endpoints. The outbox accumulates unpublished rows.
5. When the broker returns, the next cycle publishes the oldest due batch in `Sequence` order. Each row is marked `PublishedAt` only after the broker acknowledges (`Acks.All`, idempotence enabled). The Worker then consumes the backlog.

### Mitigation and recovery

- **No data loss:** the outbox row is in the same transaction as the claim change.
- **Ordering preserved:** rows are published in `Sequence` order; a failed batch backs off as a unit.
- **Recovery is automatic:** no manual action is required after the broker recovers.
- **Operations to add before production:** alert when the count of unpublished rows older than N minutes exceeds a threshold, or when `Attempts > 0`; monitor Kafka producer errors; size the outbox table/retention accordingly.

### Evidence

- `ExposureAndOutboxTests.cs`: publisher marks rows published only after acknowledgement; failed publish is retried and succeeds on a later attempt.
- `Sprint4ReliabilityTests.cs`: batch published in sequence order with backoff of remaining events on failure; rows are not published before `NextAttemptAt`.

---

## 3. Scenario 2 — Kafka broker is down or the Worker is stopped while consuming

### What happens

1. `KafkaConsumerService.ExecuteAsync` wraps `ConsumeLoopAsync` in a retry loop: if `EnsureTopicAsync`, `ConsumerBuilder.Build()` or `Subscribe` fails because Kafka is unreachable, it logs `"Kafka consumer loop stopped; retrying in 3 seconds"` and retries after 3 seconds.
2. Consumer configuration: `GroupId = chubb-exposure-worker`, `AutoOffsetReset = Earliest`, `EnableAutoCommit = false`, `EnableAutoOffsetStore = false`.
3. For each message, the Worker deserializes and calls `ExposureProcessor.ProcessAsync` in a fresh DI scope. `consumer.Commit(result)` runs **only after** the projection transaction has committed (or after a malformed/invalid message is deliberately discarded). A crash between the database commit and the offset commit causes redelivery of the same event, which the idempotency ledger handles (Scenario 3).
4. On restart, the consumer resumes from the last committed offset. A brand-new consumer group starts from `Earliest`, replays the topic and skips already-processed events, rebuilding only what is missing.

### Mitigation and recovery

- No manual recovery for a Worker restart; restarting the process resumes projection.
- If the broker is down, the Worker keeps retrying every 3 seconds and does not crash the host.
- **Residual risk:** the topic has **one partition**; while one event cannot be projected (for example the projection database is down), the consumer does not commit and that partition pauses. This is acceptable for the MVP's ordered per-claim projection but limits throughput and availability. Before production: alert on consumer lag and projection `LastProcessedAt` staleness; increase partitions only with a key/ordering review.

### Evidence

- `KafkaConsumerService.cs` retry/commit structure.
- `Sprint4ReliabilityTests.cs`: out-of-order and duplicate deliveries advance to the latest version; projection matches the latest outbox snapshot.

---

## 4. Scenario 3 — A duplicate message arrives

Duplicates are expected, not exceptional: Kafka gives at-least-once delivery, the publisher may republish a row whose broker acknowledgement was lost, and a Worker crash after commit but before offset commit causes redelivery.

### What happens in `ExposureProcessor.ProcessAsync`

```csharp
await using var transaction = await db.Database.BeginTransactionAsync(ct);
if (await db.ProcessedEvents.AnyAsync(p => p.EventId == payload.EventId, ct))
{
    await transaction.CommitAsync(ct);
    logger.LogInformation("Skipping duplicate event {EventId} ...", payload.EventId, payload.ClaimNumber);
    return false;
}
```

- `processed_events` has `EventId` as its primary key, so the ledger is enforced by the database as well as the check.
- A duplicate commits the (empty) transaction, returns `false`, and the consumer commits the offset. No `exposures` update and no `exposure_history` row are produced.
- The outbox publisher's "ack lost" case is the same: the row stays unpublished, is republished, and the Worker skips the duplicate by `EventId`.
- Note: the idempotency key is the outbox row's `Id`, which is also `ClaimEventPayload.EventId`; two different events for the same claim have different IDs and are both applied (subject to the version guard in Scenario 4).

### Evidence

- `ExposureAndOutboxTests.cs`: `ExposureProcessor` ignores a duplicate event (exposure applied once).
- `Sprint4ReliabilityTests.cs`: outbox at-least-once redelivery is idempotent in the Exposure Processor.

---

## 5. Scenario 4 — A stale or out-of-order claim event arrives

Each financial transition increments `Claim.Version` and writes a complete snapshot (`ClaimEventPayload`) including that version. Example for one claim: submit → v1 (`ClaimSubmitted`), reserve update → v2 (`ReserveChanged`), approval → v3 (`ClaimApproved`), payment → v4 (`PaymentMade`), final payment → v5 (`PaymentMade`) then v6 (`ClaimSettled`).

### What happens

`ExposureProcessor` loads the existing `exposures` row for the claim. If `payload.Version <= existing.Version`, it inserts the event into `processed_events` (so a later duplicate is also skipped), commits, logs `"Ignoring stale event ..."` and returns `false`. The newer projection is never overwritten.

```csharp
if (existing is not null && payload.Version <= existing.Version)
{
    db.ProcessedEvents.Add(new ProcessedEvent { EventId = payload.EventId, ... });
    await db.SaveChangesAsync(ct);
    await transaction.CommitAsync(ct);
    return false;
}
```

### Why versions are trustworthy

- `Version` is incremented in `ClaimService` on every event-emitting transition: reserve (`UpdateReserveAsync`), approve, reject, payment (partial increments once; final increments twice — payment snapshot then settlement snapshot).
- `RecordPaymentAsync` uses an explicit transaction with two ordered saves so `PaymentMade` (vN, `PAID`) is committed before `ClaimSettled` (vN+1, `SETTLED`); PostgreSQL identity `Sequence` preserves insertion order in the outbox.
- `ClaimSettled` at vN+1 is therefore never overtaken by the vN payment snapshot in normal operation; if delivery is reordered, the version guard keeps the newer state.

### Known limitation (deliberate)

Assignment, assessment, information requests and `BeginSettlementAsync` do not change financial amounts and do not increment `Version` or emit an outbox event. The projection's `Status` therefore reflects the last financial event (for example it stays `APPROVED` while the claim is `SETTLEMENT` until the first payment event). This is documented in `ARCHITECTURE-MAP.md` §6.4; if the exposure view must show every status immediately, the design decision is to add an event and a version bump for those transitions.

### Evidence

- `ExposureAndOutboxTests.cs`: `ExposureProcessor` ignores a stale-version snapshot.
- `Sprint4ReliabilityTests.cs`: out-of-order and duplicate deliveries while advancing to latest version; final payment event ordering (`PaymentMade` then `ClaimSettled`).
- `Sprint2FinancialTests.cs`: full-settlement projection matches claim financials and clears exposure.

---

## 6. Scenario 5 — Invalid or poison event payload

### What happens

1. `KafkaConsumerService` first deserializes JSON. A `JsonException`/`NotSupportedException`, or a payload missing `EventId`/`ClaimId`, is logged as `"Discarding malformed claim event at {Offset}"` and the offset is committed — the poison message does not loop forever.
2. `ExposureProcessor.ProcessAsync` validates the payload before opening a transaction:
   - `EventId` and `ClaimId` are non-empty GUIDs;
   - `Version > 0`;
   - `Status`, `Market` and `ClaimType` are non-empty;
   - all five amounts are non-negative;
   - the currency has a configured exchange rate (`MoneyConverter.GetRate`).
3. A validation failure throws `InvalidClaimEventException`. The consumer logs `"Discarding invalid claim event ..."` and commits the offset, so the partition continues.
4. Any other exception (database timeout, connection error) is treated as transient: the consumer logs, waits 2 seconds and retries the same message **without committing**.

### Residual risk

There is no dead-letter topic. A discarded invalid event is only in the logs and cannot be replayed from Kafka; the fix is to produce a corrected event from the source or rebuild the projection. Recommended before production: route invalid payloads to a `claim-events-dlq` topic and alert.

### Evidence

- `Sprint4ReliabilityTests.cs`: invalid payloads are rejected without being marked processed.
- `ExposureAndOutboxTests.cs`: processor validation and FX lookup.

---

## 7. Scenario 6 — Exposure projection database is unavailable

### What happens

- `ExposureReadService` wraps its reads in `try/catch` for `NpgsqlException` and `TimeoutException` (and `InvalidOperationException` in `SchemaExistsAsync`). On failure it throws `ApiException(503, "The exposure projection is temporarily unavailable. Check that the Exposure Worker database is running.")`, which the middleware renders as `application/problem+json`.
- Affected endpoints: `GET /api/v1/manager/exposure`, `GET /api/v1/manager/exposure/history`, and `GET /api/v1/manager/dashboard` (which calls `ExposureReadService` for `OutstandingLiabilityExposureMyr`).
- Unaffected: every customer and officer endpoint, claim submission, workflow actions, document upload/download, and `/health`, because they read only `chubb_claims` (or the filesystem).
- The Worker keeps retrying the current event every 2 seconds without committing its offset. Once the projection database returns, it commits and continues.
- If the exposure schema has not been created yet (Worker never ran), `SchemaExistsAsync` returns false and the exposure endpoint returns an empty summary rather than an error.

### Recovery runbook

1. Check the projection database is reachable and has the `exposures` table (`SELECT to_regclass('public.exposures');`).
2. If data is corrupted or missing, rebuild the projection from Kafka:
   - stop the Worker;
   - `TRUNCATE exposures, exposure_history, processed_events;` in `chubb_exposure`;
   - reset the consumer group offset to earliest:
     `kafka-consumer-groups --bootstrap-server localhost:9092 --group chubb-exposure-worker --topic claim-events --reset-offsets --to-earliest --execute`;
   - start the Worker and confirm `Projected ...` log lines and `processed_events` growth.
3. This rebuild requires Kafka retention to cover the outage window; configure retention accordingly before production.

### Evidence

- `Sprint6ResilienceTests.cs`: exposure endpoints return `503` when the projection database is unavailable while claims APIs remain available.

---

## 8. Scenario 7 — Concurrent updates and duplicate business keys

| Situation | Mechanism | Result |
|---|---|---|
| Two officers pick up the same `NEW` claim | `PickupClaimAsync` runs a single conditional `ExecuteUpdateAsync` (`WHERE AssignedOfficerId IS NULL AND Status = NEW`) inside a transaction | Exactly one winner; the other gets `409` (`"Claim is no longer available in the incoming queue."`) or `404` if the claim does not exist |
| Two requests modify the same claim (for example two approvals or reserve updates) | PostgreSQL `xmin` mapped as an EF Core row version on `claims`; `DbUpdateConcurrencyException` mapped to `409` by `ExceptionHandlingMiddleware` | One succeeds, the other gets `409` with "This claim was modified by another operation. Refresh the claim and try again." |
| Duplicate payment reference submitted concurrently | `claim_payments.PaymentReference` has a unique index; `RecordPaymentAsync` also pre-checks; Postgres unique violation (`23505`) is mapped to `409` | One payment is recorded; the other gets `409` ("Check for a duplicate reference and try again.") |
| Two final payments race to settle the same claim | `xmin` concurrency check plus the remaining-balance validation and unique reference | No overpayment or duplicate settlement events; covered by Sprint 6 concurrency tests |

### Evidence

- `Sprint6ResilienceTests.cs`: concurrent pickup, payments, duplicate references, approvals, reserve updates and submissions.
- `Sprint2FinancialTests.cs`: payment bounds and global reference uniqueness.

---

## 9. Operational checks

| Check | How | Healthy signal |
|---|---|---|
| Outbox backlog | `SELECT count(*), max("Sequence") FROM outbox_events WHERE "PublishedAt" IS NULL;` | Count stays near zero; `Attempts` is 0 |
| Publish failures | `SELECT "Sequence", "EventType", "Attempts", "LastError", "NextAttemptAt" FROM outbox_events WHERE "LastError" IS NOT NULL ORDER BY "Sequence" DESC LIMIT 20;` | No recent rows |
| Projection freshness | `SELECT max("LastProcessedAt") FROM exposures;` (compare with claim `UpdatedAt`) | Within seconds in normal operation |
| Projection count vs claims | Compare `count(*)` from `exposures` with claims that have at least one outbox event | Equal after catch-up |
| Consumer lag | Kafka consumer-group describe for `chubb-exposure-worker` | Lag near zero |
| Worker logs | Look for `Projected ...`, `Skipping duplicate ...`, `Ignoring stale ...`, `Discarding invalid ...`, `Failed to project ... retrying` | Duplicate/stale are informational; repeated `Failed to project` indicates a dependency outage |
| API 503 rate | Logs/metrics for `/manager/exposure*` | Zero in steady state |

### Recommended alerts before production

- Outbox rows unpublished for more than 5 minutes.
- Outbox `Attempts` increasing or `LastError` non-null.
- Kafka consumer lag above a threshold for more than 2 minutes.
- Projection `LastProcessedAt` older than 5 minutes while the API is receiving writes.
- Spike in `503` responses on manager exposure endpoints.
- Invalid/stale event log rate increasing (possible producer bug).

---

## 10. Test coverage map

| Area | Test file | What it proves |
|---|---|---|
| Outbox publish success/failure/backoff | `ExposureAndOutboxTests.cs`, `Sprint4ReliabilityTests.cs` | Rows marked published only after ack; failed batch retried with backoff; no publish before `NextAttemptAt` |
| Duplicate delivery | `ExposureAndOutboxTests.cs`, `Sprint4ReliabilityTests.cs` | Same `EventId` applied once |
| Stale / out-of-order versions | `ExposureAndOutboxTests.cs`, `Sprint4ReliabilityTests.cs` | Older version ignored; projection reaches latest version |
| Invalid payload | `Sprint4ReliabilityTests.cs` | Validation failure does not mark event processed; partition not blocked |
| Projection DB outage | `Sprint6ResilienceTests.cs` | Manager exposure returns `503`; claims APIs still work |
| Concurrency | `Sprint6ResilienceTests.cs` | Pickup, payments, approvals, reserves, submissions under concurrent requests |
| Final payment ordering | `Sprint4ReliabilityTests.cs`, `Sprint2FinancialTests.cs` | `PaymentMade` vN precedes `ClaimSettled` vN+1; projection clears exposure |

*For the full architecture context see `SYSTEM-ARCHITECTURE.md`; for request-level detail see `API-DOCUMENTATION.md`; for the business testing history see `BUSINESS_TESTING_REPORT.md`.*
