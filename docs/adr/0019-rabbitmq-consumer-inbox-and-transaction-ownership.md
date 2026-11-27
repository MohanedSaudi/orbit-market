# ADR-0019: In-House RabbitMQ Consumer Host, Single Transaction Ownership, Ambiguous Commit Recovery & Model A Inbox Deduplication

- **Status:** Accepted
- **Date:** 2026-11-27
- **Task:** ORB-007 (builds on ORB-006 / ADR-004)
- **Scope:** `Orbit.BuildingBlocks.Application.Messaging`, `Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer`

## 1. Context & Codebase Findings

ORB-006 delivered the in-house `RabbitMQ.Client` 7.3.0 publisher with confirms, durable topic exchanges (`orbit.<module>`), durable quorum queues (`x-dead-letter-exchange = orbit.dlx`, `x-dead-letter-routing-key = <queue>`, `x-dead-letter-strategy = at-least-once`, `x-overflow = reject-publish`), 5-stage exponential TTL retry queues (`1s, 5s, 30s, 2m, 10m`), dead-letter queues (`<queue>.dlq`), and the `FOR UPDATE SKIP LOCKED` outbox worker.

Inspection of the read-only `Persistence` and `Messaging/Publisher` layers established five binding constraints:
1. `InboxMessageConfiguration` defines `PRIMARY KEY (event_id)` on `<schema>.inbox_messages` with `type`, `version`, `occurred_at`, `aggregate_id`, `aggregate_version`, and `payload (jsonb)` — no `consumer_id` column.
2. `ModuleDbContextBase.SaveChangesAsync()` automatically stages `OutboxMessage` rows for tracked `IHasDomainEvents` aggregates inside the active transaction and populates `CorrelationId`, `CausationId`, and `TraceParent` from an injected `IOutboxContext` (falling back to `Activity.Current?.Id`).
3. `EfUnitOfWork<TDbContext>.BeginTransactionAsync()` unconditionally opens a new EF Core transaction, conflicting with any active consumer-owned transaction.
4. `RabbitMqConnectionProvider` enables `AutomaticRecoveryEnabled = true` and `TopologyRecoveryEnabled = true` with default `ConsumerDispatchConcurrency = 1`.
5. `RabbitMqTopologyInitializer` provisions `orbit.dlx` + `<queue>.dlq` + `at-least-once` DLX + `reject-publish` overflow, and leaves `x-delivery-limit` unset on main queues (allowing operator policy configuration on RabbitMQ 4.0 without redeclaring queues).

## 2. Core Decisions

### 2.1 Retry Semantics (1A) & Topology Consistency
- `RabbitMqRetrySchedule.Stages` is the single source of truth: exactly **5 ordered retry stages** (`1s, 5s, 30s, 2m, 10m`) with unique valid suffixes (`^\.[a-z0-9._-]+$`) and strictly positive TTLs.
- Initial delivery (`x-orbit-retry-count = 0` or absent) + 5 retries (`1..5`) yields **6 normal-path handler attempts**; failure at `retryCount = 5` routes to `<queue>.dlq` via `orbit.dlx` (`retries_exhausted`).
- Malformed, negative, non-integer, or `> 5` retry headers route directly to DLQ (`invalid_retry_metadata`).
- Short Testcontainers retry TTL overrides must be applied to both the RabbitMQ retry queue declarations and `RabbitMqConsumerOptions.RetryStages`.
- When `ValidateTopologyOnStartup = true` (default), `StartAsync` passively verifies (`QueueDeclarePassiveAsync`) that the main queue, all 5 retry stage queues, and `<queue>.dlq` exist without redeclaring production queues.

### 2.2 Poison Messages vs. Critical Infrastructure / Configuration Failures (2A)
- **Poison / non-retryable messages** (immediate confirmed publish to `<queue>.dlq` with sanitized/bounded headers and raw body bytes preserved, then ACK): `malformed_json`, `invalid_envelope`, `unknown_event_type`, `unsupported_event_version`, `payload_deserialization_failed`, `invalid_retry_metadata`, and explicit `NonRetryableIntegrationEventException`.
- **Critical infrastructure / configuration / invariant violations** (`missing_handler`, `handler_transaction_violation`, `event_identity_collision`):
  - Startup validation (`ValidateHandlersOnStartup = true` default) verifies DI handlers for registered event types matching queue routing keys, valid `ModuleDbContextBase` / `IDbConnectionFactory` wiring, and absence of retrying EF Core execution strategies (`RetriesOnFailure`) **before** subscribing.
  - At runtime, these failures **never drain valid business messages to the DLQ**: the host rolls back any open transaction, emits high-severity logs and dedicated metrics, `BasicNack(multiple: false, requeue: true)` preserves the message, and **suspends the affected queue consumer** (recording it in `FaultedQueues`) until operators remediate.
- **Host shutdown cancellation** is never classified as a business failure and never consumes the retry budget.

### 2.3 Single Transaction Ownership — Prevention vs. Detection & `EfUnitOfWork` Compatibility (3A)
`RabbitMqConsumerHost` is the sole owner of one DI scope and one PostgreSQL `ReadCommitted` transaction per delivery (EF Core `ModuleDbContextBase` or Dapper `IDbConnectionFactory`), populating scoped `ConsumerOutboxContext : IOutboxContext` so cascading outbox rows automatically inherit `CorrelationId`, `CausationId = incoming EventId`, and `TraceParent`.

| Enforcement Layer | Mechanism | Scope & Honest Limitations |
|---|---|---|
| **Compile-time prevention** | `IConsumerTransactionAccessor` exposes only scoped Dapper execution methods (`ExecuteAsync`, `QueryAsync`, `QuerySingleAsync`, `QuerySingleOrDefaultAsync`, `ExecuteScalarAsync`, `Schema`, `HasActiveTransaction`) — **never raw `DbConnection` or `DbTransaction`**. | Mechanically prevents Dapper handlers from calling `Commit`, `Rollback`, `Dispose`, or `BeginTransaction`. |
| **Startup prevention** | Rejects `EnableRetryOnFailure` (`RetriesOnFailure == true`), mismatched schemas, missing `IDbConnectionFactory`, and incompatible same-schema modes in `StartAsync`. | Prevents EF Core execution strategies from replaying partial handler logic outside inbox ownership. |
| **Runtime fail-closed detection** | Verifies `dbContext.Database.CurrentTransaction` before and after handlers, and verifies the underlying `DbTransaction.Connection` is still live/uncommitted before host `SaveChangesAsync` + `CommitAsync`. Violating handlers trigger `HandlerTransactionViolation` (pipeline suspended, never silently ACKed). | Because `ModuleDbContextBase` is read-only (`Persistence/`) and exposes `DbContext.Database`, direct calls to `dbContext.Database.CommitTransactionAsync()` or creating independent contexts via `IDbContextFactory` cannot be prevented at compile time; direct unauthorized commits cannot be undone once committed, so fail-closed suspension halts the buggy pipeline immediately. |
| **`EfUnitOfWork<TDbContext>` compatibility** | Handlers must mutate aggregates/repositories directly on the scoped `ModuleDbContextBase` or via `IConsumerTransactionAccessor` — **never** invoke transaction-owning `IUnitOfWork` / `UnitOfWorkBehavior` commands inside a consumer transaction. (A no-op `IUnitOfWork` adapter is deliberately rejected because a `Result.Failure` command would leave dirty `ChangeTracker` mutations uncommitted by the command yet committed by the host!) | Direct or indirect `EfUnitOfWork.BeginTransactionAsync()` fails immediately with transaction conflict, rolls back inbox + business + outbox rows, and is classified as a transaction ownership violation. |

### 2.4 Ambiguous PostgreSQL Commit Outcomes (`CommitOutcomeUnknown`)
- `CommitAsync()` is isolated from handler execution. If `CommitAsync()` throws (e.g., network drop after PostgreSQL WAL commit):
  1. Detach `IConsumerTransactionAccessor` and dispose the failed transaction/connection immediately.
  2. Emit `orbit.messaging.commit.unknown` metric and `CommitOutcomeUnknown` warning log.
  3. Open a **fresh** authoritative PostgreSQL connection to query `<schema>.inbox_messages WHERE event_id = @EventId`.
  4. **Row exists & identity matches:** Commit succeeded — record `orbit.messaging.consumed (outcome=commit_verified)` and ACK without consuming retry budget.
  5. **Row exists & identity conflicts:** Escalate as `EventIdentityCollision` (never silently ACK; suspend queue).
  6. **Row absent or fresh DB verification fails:** Do NOT ACK and do NOT consume `x-orbit-retry-count`; apply bounded recovery backoff (no DB locks held) and `BasicNack(requeue: true)` for safe redelivery with the original `EventId`.

### 2.5 Model A Inbox Deduplication, Identity Collisions & Distributed Deployment Invariants
- Single-statement `INSERT INTO "<schema>".inbox_messages (...) VALUES (..., CAST(@Payload AS jsonb), ...) ON CONFLICT (event_id) DO NOTHING`.
- On `0` rows affected, verify persisted `(type, version, aggregate_id, aggregate_version, payload)` against incoming envelope (using `JsonNode.DeepEquals` for PostgreSQL `jsonb` key-order/whitespace normalization):
  - **Match:** Legitimate duplicate → rollback empty tx, record `duplicates` + `consumed (outcome=duplicate)`, ACK.
  - **Mismatch:** Incompatible `EventId` collision → emit `identity.collisions` + high-severity log, do NOT ACK, requeue and suspend queue. *(Limitation: non-persisted AMQP headers and exact JSON whitespace are not stored in `inbox_messages`, so equivalence covers persisted identity fields and semantic JSON payload.)*
- **Process-local validation:** `ConsumerRegistrationValidator` uses exact AMQP 0-9-1 topic wildcard overlap (`*`, `#`) to reject overlapping bindings on the same schema.
- **Distributed deployment invariants:** Process-local validation cannot inspect separate worker processes/deployments. All worker replicas consuming one logical pipeline must deploy compatible handler sets; independent deployments must never share a module inbox schema for overlapping events; rolling handler changes must preserve Model A all-or-nothing semantics.

### 2.6 RabbitMQ Recovery Ownership, Quorum Delivery-Limit & Concurrency Lifecycle
- **Single-owner recovery:** `RabbitMqConnectionProvider` enables `AutomaticRecoveryEnabled` + `TopologyRecoveryEnabled`. To prevent duplicate subscriptions after broker disconnect/restart or broker-initiated cancellation (`UnregisteredAsync`), `RabbitMqConsumerHost` cancels and **disposes** the old `IChannel` in its `finally` block before opening any replacement channel (detaching it from `AutorecoveringConnection` topology recovery). Every ACK/NACK targets strictly the originating delivery channel (never a replacement channel).
- **Quorum queue safety (RabbitMQ 4.0):** Normal 5-stage retries ACK the original delivery so quorum `x-delivery-count` stays 0. Retry/DLQ transfers use an exclusively leased confirmed publish channel with `mandatory: true` forced independently of `RabbitMqOptions.Mandatory`; unroutable/NACK/timeout/disconnect transfers never ACK the original message and never increment retry/DLQ metrics. During repeated transfer failures, bounded backoff precedes `BasicNack(requeue: true)` with no DB locks held; if an operator configures `x-delivery-limit`, RabbitMQ 4.0 dead-letters via `orbit.dlx` → `<queue>.dlq` using `at-least-once` + `reject-publish`.
- **Actual concurrency & graceful shutdown:** `ReceivedAsync` copies `Body.ToArray()` and headers synchronously and dispatches onto the ThreadPool bounded by `MaxConcurrency` (`SemaphoreSlim`), delivering true simultaneous handler execution even when `ConnectionFactory.ConsumerDispatchConcurrency == 1`. On shutdown: (1) `BasicCancelAsync` stops new deliveries; (2) queued-but-unstarted deliveries stop waiting on `stoppingToken` and requeue; (3) already-active handlers get `GracefulDrainTimeout` to commit & ACK cleanly; (4) on timeout, cooperative `drainAbortCts` cancels active handlers and channels close only after handlers finish cleanup so DB resources are never disposed underneath an active handler.

### 2.7 Observability Outcomes
Reuses `MessagingTelemetry.ActivitySource` (`ActivityKind.Consumer`, W3C `traceparent` UTF-8 `byte[]`/string + envelope fallback, no-listener preservation) and meter `Orbit.Messaging` (no OTel SDK packages; `ORB-020` deferred). Emits low-cardinality instruments: `orbit.messaging.handler.attempts`, `orbit.messaging.consumed` (`processed|duplicate|commit_verified`), `orbit.messaging.duplicates`, `orbit.messaging.failed` (`business|poison|infrastructure`), `orbit.messaging.retries`, `orbit.messaging.dlq`, `orbit.messaging.transfer.failed`, `orbit.messaging.commit.unknown`, `orbit.messaging.ack.failed`, `orbit.messaging.identity.collisions`, `orbit.messaging.tx.violations`, `orbit.messaging.infrastructure.failures`, `orbit.messaging.processing.duration`, `orbit.messaging.transaction.duration`, and `orbit.messaging.inflight`. Committed DB tx followed by ACK failure records `consumed (processed)` + `ack.failed` — never `failed`.

## 3. Guarantees & Deferred Improvements
- **Guarantee:** At-least-once RabbitMQ transport with idempotent committed PostgreSQL effects within each module schema's Model A deduplication boundary. External HTTP/email/blob side effects are not protected by inbox rollback/deduplication. Duplicate retry/DLQ entries remain possible on crash between confirmed transfer publish and original ACK.
- **Deferred:** Composite `PRIMARY KEY (event_id, consumer_id)` if independent same-schema consumers are ever required; inbox retention/TTL pruning respecting replay windows; DLQ replay tool with audit trail; OTel SDK exporters (`ORB-020`).
