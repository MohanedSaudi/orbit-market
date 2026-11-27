# ADR-0019: In-House RabbitMQ Consumer Host, Single Transaction Ownership, Ambiguous Commit Recovery & Model A Inbox Deduplication

- **Status:** Accepted
- **Date:** 2026-11-27
- **Task:** ORB-007 (builds on ORB-006 / ADR-004)
- **Scope:** `Orbit.BuildingBlocks.Application.Messaging`, `Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer`

## 1. Context & Codebase Findings

ORB-006 delivered the in-house `RabbitMQ.Client` 7.3.0 publisher with confirms, durable topic exchanges (`orbit.<module>`), durable quorum queues (`x-dead-letter-exchange = orbit.dlx`, `x-dead-letter-routing-key = <queue>`, `x-dead-letter-strategy = at-least-once`, `x-overflow = reject-publish`), 5-stage exponential TTL retry queues (`1s, 5s, 30s, 2m, 10m`), dead-letter queues (`<queue>.dlq`), and the `FOR UPDATE SKIP LOCKED` outbox worker.

Inspection of the read-only `Persistence`, `Messaging/Publisher`, and `rabbitmq:4.0-alpine` (RabbitMQ **4.0.9**) runtime established five binding constraints:
1. `InboxMessageConfiguration` defines `PRIMARY KEY (event_id)` on `<schema>.inbox_messages` with `type`, `version`, `occurred_at`, `aggregate_id`, `aggregate_version`, and `payload (jsonb)` — no `consumer_id` column.
2. `ModuleDbContextBase.SaveChangesAsync()` automatically stages `OutboxMessage` rows for tracked `IHasDomainEvents` aggregates inside the active transaction and populates `CorrelationId`, `CausationId`, and `TraceParent` from an injected `IOutboxContext` (falling back to `Activity.Current?.Id`).
3. `EfUnitOfWork<TDbContext>.BeginTransactionAsync()` unconditionally opens a new EF Core transaction, conflicting with any active consumer-owned transaction.
4. `RabbitMqConnectionProvider` enables `AutomaticRecoveryEnabled = true` and `TopologyRecoveryEnabled = true` with default `ConsumerDispatchConcurrency = 1`.
5. `RabbitMqTopologyInitializer` provisions `orbit.dlx` + `<queue>.dlq` + `at-least-once` DLX + `reject-publish` overflow and leaves `x-delivery-limit` unset on main queues. On **RabbitMQ 4.0+ (verified 4.0.9)**, leaving `x-delivery-limit` unset enforces a **built-in default `delivery-limit` of `20`** (NOT unlimited redeliveries), unless overridden by a RabbitMQ operator policy (`delivery-limit`) or queue argument (`x-delivery-limit = -1`, discouraged due to Raft log growth).

## 2. Core Decisions

### 2.1 Retry Semantics (1A) & Topology Validation Boundaries
- `RabbitMqRetrySchedule.Stages` is the single source of truth: exactly **5 ordered retry stages** (`1s, 5s, 30s, 2m, 10m`) with unique valid suffixes (`^\.[a-z0-9._-]+$`) and strictly positive TTLs.
- Initial delivery (`x-orbit-retry-count = 0` or absent) + 5 retries (`1..5`) yields **6 normal-path handler attempts**; failure at `retryCount = 5` routes to `<queue>.dlq` via `orbit.dlx` (`retries_exhausted`).
- Malformed, negative, non-integer, or `> 5` retry headers route directly to DLQ (`invalid_retry_metadata`).
- Short Testcontainers retry TTL overrides must be applied to both the RabbitMQ retry queue declarations and `RabbitMqConsumerOptions.RetryStages`.
- **Topology validation limitations:** When `ValidateTopologyOnStartup = true` (default), `StartAsync` calls `QueueDeclarePassiveAsync` on each main queue, all 5 retry stage queues, and `<queue>.dlq`. `QueueDeclarePassiveAsync` verifies **queue existence and reachability only** — it does **not** verify TTL values, `x-queue-type = quorum`, exchange bindings, `x-overflow`, or DLX arguments. **ORB-006 `RabbitMqTopologyInitializer`** and deployment/broker policies are the authoritative topology owners (no RabbitMQ Management HTTP API dependency is introduced).

### 2.2 Poison Messages vs. Critical Infrastructure Failures & `FaultedQueues` Recovery (2A)
- **Poison / non-retryable messages** (immediate confirmed publish to `<queue>.dlq` with sanitized/bounded headers and raw body bytes preserved, then ACK): `malformed_json`, `invalid_envelope`, `unknown_event_type`, `unsupported_event_version`, `payload_deserialization_failed`, `invalid_retry_metadata`, and explicit `NonRetryableIntegrationEventException`.
- **Critical infrastructure / configuration / invariant violations** (`missing_handler`, `handler_transaction_violation`, `event_identity_collision`):
  - Startup validation (`ValidateHandlersOnStartup = true` default) verifies DI handlers for registered event types matching queue routing keys, valid `ModuleDbContextBase` / `IDbConnectionFactory` wiring, and absence of retrying EF Core execution strategies (`RetriesOnFailure`) **before** subscribing.
  - At runtime, these failures **never drain valid business messages to the DLQ**: the host rolls back any open transaction, emits `LogLevel.Critical` (`EventId 3215`) and dedicated counters (`orbit.messaging.infrastructure.failures`, `orbit.messaging.tx.violations`, `orbit.messaging.identity.collisions`), `BasicNack(multiple: false, requeue: true)` preserves the message, records `FaultedQueues[queueName] = reasonCode`, and **suspends only the affected queue consumer**.
- **`FaultedQueues` operational recovery contract:**
  - **Isolation:** Each queue owns an independent `queueSuspendCts`; suspending one faulted queue does **not** affect other healthy queues.
  - **No accidental resubscription:** `queueSuspendCts.CancelAsync()` terminates that queue's `RunQueueLoopAsync` loop, and its `finally` block calls `BasicCancelAsync` and `await channel.DisposeAsync()` — detaching the channel from `AutorecoveringConnection` topology recovery so broker reconnects can never resubscribe a suspended queue.
  - **Observability & health:** Exposed via `RabbitMqConsumerHost.FaultedQueues`, critical structured logs, and infrastructure failure metrics (readiness health-check integration wired in host bootstrap / `ORB-020`).
  - **Recovery procedure:** Operators diagnose the root cause from logs/metrics, deploy the fix or remediate the colliding event/inbox record, and **restart the worker process** to clear suspension (restart-based recovery is the supported ORB-007 procedure; interactive admin resume/replay UI is deferred).
- **Host shutdown cancellation** is never classified as a business failure and never consumes the business retry budget.

### 2.3 Single Transaction Ownership — Prevention vs. Detection, `Result.Failure` & `EfUnitOfWork` (3A)
`RabbitMqConsumerHost` is the sole owner of one DI scope and one PostgreSQL `ReadCommitted` transaction per delivery (EF Core `ModuleDbContextBase` or Dapper `IDbConnectionFactory`), populating scoped `ConsumerOutboxContext : IOutboxContext` so cascading outbox rows automatically inherit `CorrelationId`, `CausationId = incoming EventId`, and `TraceParent`.

| Enforcement Layer | Mechanism | Scope & Honest Limitations |
|---|---|---|
| **Compile-time API restriction** | `IConsumerTransactionAccessor` exposes only scoped Dapper execution methods (`ExecuteAsync`, `QueryAsync`, `QuerySingleAsync`, `QuerySingleOrDefaultAsync`, `ExecuteScalarAsync`, `Schema`, `HasActiveTransaction`) — **never raw `DbConnection` or `DbTransaction`**. | Prevents direct .NET `Commit`/`Rollback`/`Dispose`/`BeginTransaction` API calls through the accessor. **Not an absolute security boundary:** unrestricted SQL strings (e.g., passing raw `"COMMIT"` to `ExecuteAsync`) are not parsed/sandboxed by the accessor. |
| **Startup prevention** | Rejects `EnableRetryOnFailure` (`RetriesOnFailure == true`), mismatched schemas, missing `IDbConnectionFactory`, and incompatible same-schema modes in `StartAsync`. | Prevents EF Core execution strategies from replaying partial handler logic outside inbox ownership. |
| **Runtime fail-closed detection** | Verifies `dbContext.Database.CurrentTransaction` before and after handlers and verifies underlying `DbTransaction.Connection is not null` before host `SaveChangesAsync` + `CommitAsync`. Violating handlers trigger `HandlerTransactionViolation` (pipeline suspended, never silently ACKed). | Because read-only `ModuleDbContextBase` inherits `DbContext`, direct `dbContext.Database.CommitTransactionAsync()` or `IDbContextFactory` creation cannot be blocked at compile time; an already-committed rogue transaction cannot be undone, so fail-closed suspension halts the buggy pipeline immediately. |
| **`Result.Failure` & `EfUnitOfWork` contract** | `IIntegrationEventHandler<TEvent>.HandleAsync` returns `Task` (never `Task<Result>`). Handlers must **never** invoke transaction-owning `IUnitOfWork` / `UnitOfWorkBehavior` commands inside a consumer transaction (a no-op `IUnitOfWork` adapter is prohibited because a `Result.Failure` command would leave dirty `ChangeTracker` mutations that the host would commit). | Handlers calling domain/application methods returning `Result` **must inspect `result.IsFailure` before mutating tracked EF Core entities** (or throw a retryable / `NonRetryableIntegrationEventException` to trigger full rollback), ensuring failed `Result` outcomes can never silently commit partial EF changes. Direct/indirect `EfUnitOfWork.BeginTransactionAsync()` fails closed and rolls back inbox, business, and outbox writes. |

### 2.4 Ambiguous PostgreSQL Commit Outcomes (`CommitOutcomeUnknown`)
- `CommitAsync()` is isolated from handler execution. If `CommitAsync()` throws (e.g., network drop after PostgreSQL WAL commit):
  1. Detach `IConsumerTransactionAccessor` and dispose the failed transaction/connection immediately.
  2. Emit `orbit.messaging.commit.unknown` and `CommitOutcomeUnknown` warning log.
  3. Open a **fresh** authoritative PostgreSQL connection to query `<schema>.inbox_messages WHERE event_id = @EventId`.
  4. **Row exists & identity matches:** Commit succeeded — record `orbit.messaging.consumed (outcome=commit_verified)` and ACK without consuming retry budget.
  5. **Row exists & identity conflicts:** Escalate as `EventIdentityCollision` (never silently ACK; suspend queue).
  6. **Row absent or fresh DB verification fails:** Do NOT ACK and do NOT consume `x-orbit-retry-count`; apply bounded recovery backoff (no DB locks held) and `BasicNack(requeue: true)` for safe redelivery with the original `EventId`.

### 2.5 Model A Inbox Deduplication, Identity Collisions & Distributed Deployment Invariants
- Single-statement `INSERT INTO "<schema>".inbox_messages (...) VALUES (..., CAST(@Payload AS jsonb), ...) ON CONFLICT (event_id) DO NOTHING`.
- On `0` rows affected, verify persisted `(type, version, aggregate_id, aggregate_version, payload)` against incoming envelope (using `JsonNode.DeepEquals` for PostgreSQL `jsonb` normalization):
  - **Match:** Legitimate duplicate → rollback empty tx, record `duplicates` + `consumed (outcome=duplicate)`, ACK.
  - **Mismatch:** Incompatible `EventId` collision → emit `identity.collisions` + critical log, do NOT ACK, requeue and suspend queue. *(Limitation: non-persisted AMQP headers and exact JSON whitespace are not stored in `inbox_messages`.)*
- **Process-local vs. distributed validation:** `ConsumerRegistrationValidator` uses exact AMQP 0-9-1 topic wildcard overlap (`*`, `#`) to reject overlapping bindings on the same schema within one process. It does not inspect separately deployed worker binaries: all worker replicas consuming one logical pipeline must run compatible handler sets, independent deployments must not share an inbox schema boundary for overlapping events, and rolling changes must preserve Model A all-or-nothing semantics.

### 2.6 RabbitMQ Recovery Ownership, Quorum Delivery-Limit (RabbitMQ 4.0.9) & Graceful Shutdown Contract
- **Single-owner recovery:** Because `RabbitMqConnectionProvider` enables `AutomaticRecoveryEnabled` + `TopologyRecoveryEnabled`, `RabbitMqConsumerHost` handles both `ChannelShutdownAsync` and `consumer.UnregisteredAsync` by cancelling and **disposing** the old `IChannel` in `finally` before creating any replacement channel — preventing `AutorecoveringConnection` from resurrecting duplicate subscriptions. Every ACK/NACK targets strictly the originating delivery channel.
- **Quorum queue delivery-limit & dead-letter safety (RabbitMQ 4.0.9):**
  - On RabbitMQ 4.0.9, quorum queues without explicit `x-delivery-limit` enforce a **default `delivery-limit` of `20`** (configurable via broker policy `delivery-limit`).
  - Normal 5-stage retries publish to `<queue>.retry.*` and ACK the original delivery, keeping `x-delivery-count = 0` so normal retries never consume the broker's `delivery-limit`.
  - Repeated requeues (`BasicNack(requeue: true)` or unacked channel close during sustained broker transfer outages or repeated restarts of a suspended queue) increment `x-delivery-count`; upon exhausting the effective `delivery-limit` (default `20` or operator policy), RabbitMQ 4.0 dead-letters the message via ORB-006's `x-dead-letter-exchange = orbit.dlx`, `x-dead-letter-routing-key = <queue>`, `x-dead-letter-strategy = at-least-once`, `x-overflow = reject-publish` into `<queue>.dlq`.
  - When `<queue>.dlq` is temporarily unavailable or full: broker-side `at-least-once` dead-lettering retries transfer without dropping the message; application-side `ConsumerRetryRouter` forces `mandatory: true` independently of `RabbitMqOptions.Mandatory`, refuses to ACK on return/NACK/timeout/disconnect, records `orbit.messaging.transfer.failed`, and requeues after bounded backoff with no DB locks held.
- **Actual concurrency & cooperative graceful shutdown contract:**
  - `ReceivedAsync` copies `Body.ToArray()` and headers synchronously and dispatches onto the ThreadPool bounded by `MaxConcurrency` (`SemaphoreSlim`), achieving simultaneous handler execution even with `ConsumerDispatchConcurrency = 1`.
  - **Cooperative cancellation:** Both `HandlerExecutionTimeout` and post-drain cancellation (`drainAbortCts`) are **cooperative** via `CancellationToken` — handlers must pass `cancellationToken` to all async DB/I/O calls (no hard thread aborts).
  - **Shutdown sequence:** (1) `BasicCancelAsync` stops new deliveries; (2) queued-but-unstarted deliveries stop waiting on `stoppingToken` and requeue; (3) active handlers have `GracefulDrainTimeout` to commit & ACK cleanly; (4) on drain deadline, `drainAbortCts` requests cooperative cancellation and waits up to 5 s cleanup buffer before closing the RabbitMQ channel so unacked deliveries recover on another replica.
  - **Non-cooperative handler fallback:** Database connections, transactions, and `DbContext` instances are **never** disposed from outside the handler task while it is still executing; they are disposed solely inside the handler task's own `finally` block (bounded by PostgreSQL `DatabaseCommandTimeout` or OS process termination).
  - **Timeout alignment:** Production hosts must configure `HostOptions.ShutdownTimeout >= GracefulDrainTimeout + 5s` (e.g., `GracefulDrainTimeout = 15s`, `HostOptions.ShutdownTimeout = 25s`, Kubernetes `terminationGracePeriodSeconds >= 35s`).

### 2.7 Observability Outcomes
Reuses `MessagingTelemetry.ActivitySource` (`ActivityKind.Consumer`, W3C `traceparent` UTF-8 `byte[]`/string + envelope fallback, no-listener preservation) and meter `Orbit.Messaging` (no OTel SDK packages; `ORB-020` deferred). Emits low-cardinality instruments: `orbit.messaging.handler.attempts`, `orbit.messaging.consumed` (`processed|duplicate|commit_verified`), `orbit.messaging.duplicates`, `orbit.messaging.failed` (`business|poison|infrastructure`), `orbit.messaging.retries`, `orbit.messaging.dlq`, `orbit.messaging.transfer.failed`, `orbit.messaging.commit.unknown`, `orbit.messaging.ack.failed`, `orbit.messaging.identity.collisions`, `orbit.messaging.tx.violations`, `orbit.messaging.infrastructure.failures`, `orbit.messaging.processing.duration`, `orbit.messaging.transaction.duration`, and `orbit.messaging.inflight`. Committed DB tx followed by ACK failure records `consumed (processed)` + `ack.failed` — never `failed`.

## 3. Guarantees & Deferred Improvements
- **Guarantee:** At-least-once RabbitMQ transport with idempotent committed PostgreSQL effects within each module schema's Model A deduplication boundary — **not** distributed exactly-once execution of arbitrary handler code or external HTTP/email/blob side effects. Duplicate retry/DLQ copies remain possible on crash between confirmed transfer publish and original ACK.
- **Deferred:** Composite `PRIMARY KEY (event_id, consumer_id)` if independent same-schema consumers are ever required; inbox retention/TTL pruning respecting replay windows; DLQ replay tool & admin queue-resume UI; OTel SDK exporters & `/health/ready` wiring (`ORB-020`).
