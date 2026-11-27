# Orbit Market — In-House Messaging Developer & Operations Guide (ORB-006 & ORB-007)

This guide is the complete reference for Orbit Market's in-house RabbitMQ messaging framework built in **ORB-006** (publisher, topology provisioner, transactional outbox worker) and **ORB-007** (consumer host, transactional inbox deduplication, 5-stage retry/DLQ router, ambiguous commit recovery, and observability).

- **Architecture Decision Records:** `docs/spec/07-decisions.md` (ADR-004), [ADR-0018](file:///e:/CS/Projects/AI/Antigravity/orbit-market/docs/adr/0018-r1-delivery-and-platform-decisions.md), [ADR-0019](file:///e:/CS/Projects/AI/Antigravity/orbit-market/docs/adr/0019-rabbitmq-consumer-inbox-and-transaction-ownership.md)
- **Event Catalogue Spec:** [03-events.md](file:///e:/CS/Projects/AI/Antigravity/orbit-market/docs/spec/03-events.md)
- **Pre-Production Hardening Backlog:** [messaging-resilience-followup.md](file:///e:/CS/Projects/AI/Antigravity/orbit-market/docs/plans/messaging-resilience-followup.md)

---

## 1. Architecture Overview & Delivery Guarantees

### 1.1 End-to-End Message Lifecycle

```mermaid
sequenceDiagram
  autonumber
  participant Cmd as Producer Command Handler
  participant PDB as Producer Schema (PostgreSQL)
  participant Outbox as OutboxPublisherWorker (ORB-006)
  participant RMQ as RabbitMQ 4.0 (Topic Exchange + Quorum Queues)
  participant Host as RabbitMqConsumerHost (ORB-007)
  participant CDB as Consumer Schema (PostgreSQL)
  participant Retry as Retry Queues (1s, 5s, 30s, 2m, 10m) / DLQ

  Cmd->>PDB: 1 TX: Aggregate write + outbox_messages row
  Outbox->>PDB: SELECT ... WHERE processed_at IS NULL FOR UPDATE SKIP LOCKED
  Outbox->>RMQ: BasicPublishAsync (mandatory=true, publisher confirms, W3C traceparent)
  RMQ-->>Outbox: Broker Confirm
  Outbox->>PDB: UPDATE outbox_messages SET processed_at = now() & Commit

  RMQ-)Host: Deliver message (manual ACK, PrefetchCount, body copied immediately)
  Host->>CDB: BEGIN TX (ReadCommitted) -> INSERT inbox_messages ON CONFLICT DO NOTHING
  alt 0 rows affected & persisted identity matches
    Host->>CDB: Rollback empty TX
    Host-->>RMQ: BasicAck(multiple=false) & skip
  else 0 rows affected & identity collides (EventId collision)
    Host->>CDB: Rollback TX
    Host-->>RMQ: BasicNack(requeue=true) & suspend queue (FaultedQueues)
  else 1 row inserted (new event)
    Host->>CDB: Run all module IIntegrationEventHandler<T> + SaveChanges (incl. cascading outbox)
    Host->>CDB: COMMIT TX
    Host-->>RMQ: BasicAck(multiple=false)
  end

  alt Handler throws retryable error (attempt 1..5)
    Host->>CDB: Rollback & dispose TX (zero DB locks held during broker I/O)
    Host->>Retry: Confirmed mandatory=true publish to <queue>.retry.<stage>
    Retry-->>Host: Confirm
    Host-->>RMQ: BasicAck(original delivery)
    Retry--)RMQ: TTL expires -> dead-letter back to <queue>
  else Handler fails at retryCount == 5 (attempt 6) OR Poison / NonRetryable
    Host->>CDB: Rollback & dispose TX
    Host->>Retry: Confirmed mandatory=true publish to orbit.dlx -> <queue>.dlq
    Retry-->>Host: Confirm
    Host-->>RMQ: BasicAck(original delivery)
  end
```

### 1.2 Explicit Delivery Guarantees & Non-Guarantees

| Guarantee | What Orbit Provides | What Orbit Does **NOT** Claim |
|---|---|---|
| **Transport** | **At-least-once** delivery over RabbitMQ 4.0 durable quorum queues with publisher confirmations. | Not distributed exactly-once delivery. |
| **Database Effects** | **Idempotent committed PostgreSQL effects** per module schema via Model A `PRIMARY KEY (event_id)` inbox deduplication inside the same transaction as business writes & cascading outbox rows. | Handler C# code may execute >1 time after rollbacks, crashes, or ACK loss. |
| **External Side Effects** | Handlers can emit cascading outbox events or pass `context.EventId` as a provider idempotency key. | External HTTP calls, emails, SMS, and blob uploads are **not** rolled back by PostgreSQL transactions. |
| **Ordering** | `ConsumeContext<TEvent>` exposes `AggregateId` and `AggregateVersion` so handlers can ignore stale events. | RabbitMQ retries and concurrent consumers do **not** guarantee strict global FIFO ordering. |

---

## 2. Component Inventory

### Application Layer (`Orbit.BuildingBlocks.Application.Messaging`) — Transport-Independent
| Type | Purpose |
|---|---|
| `IntegrationEventEnvelope` | Canonical immutable envelope (`EventId`, `Type`, `Version`, `OccurredAt`, `CorrelationId`, `CausationId`, `TraceParent`, `AggregateId`, `AggregateVersion`, `Payload`). |
| `PublishContext` | Metadata record passed to `IPublishEndpoint.PublishAsync`. |
| `IPublishEndpoint` | Publishing abstraction (`PublishAsync<TMessage>`, `PublishEnvelopeAsync`). |
| `ConsumeContext<TEvent>` | Metadata + deserialized payload passed to `IIntegrationEventHandler<TEvent>` (includes `Attempt` 1..6 and `RetryCount` 0..5). |
| `IIntegrationEventHandler<TEvent>` | Module consumer interface (`Task HandleAsync(ConsumeContext<TEvent>, CancellationToken)`). |
| `IIntegrationEventTypeRegistry` / `IntegrationEventTypeRegistry` | Explicit startup mapping from stable `(eventType, version)` (e.g., `ordering.order-group-placed`, v1) to Contracts CLR payload types. |
| `NonRetryableIntegrationEventException` | Transport-independent exception carrying a stable machine-readable `ReasonCode` to route directly to DLQ without retrying. |

### Infrastructure Publisher (`Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher`) — ORB-006
| Type | Purpose |
|---|---|
| `RabbitMqOptions` | Connection URI (never logged), `Mandatory` (default `true`), timeouts, `MaxChannelPoolSize`, `DeadLetterExchangeName` (`orbit.dlx`). |
| `IRabbitMqConnectionProvider` / `RabbitMqConnectionProvider` | Single long-lived `RabbitMQ.Client` v7 connection with per-operation confirmed publish channels and regular channels. |
| `IRoutingKeyResolver` / `DefaultRoutingKeyResolver` | Maps module `m` → topic exchange `orbit.m` and defaults routing key to `envelope.Type`. |
| `MessagingIdentifiers` | Strict regex validators for module names, PostgreSQL schema names, and queue names. |
| `IIntegrationEventEnvelopeSerializer` / `SystemTextJsonEnvelopeSerializer` | UTF-8 `System.Text.Json` envelope/payload serializer (`JsonSerializerDefaults.Web`, case-insensitive). |
| `RabbitMqRetrySchedule` | Single source of truth for the 5 exponential retry stages (`1s, 5s, 30s, 2m, 10m`). |
| `RabbitMqTopologyInitializer` | Idempotently declares `orbit.dlx`, `orbit.<module>` exchanges, quorum main queues, 5 TTL quorum retry queues, and `<queue>.dlq`. |
| `RabbitMqEventPublisher` | Confirmed `IPublishEndpoint` with exclusive pooled confirm channels, `BasicReturnAsync` capture, bounded timeouts, and W3C `traceparent` injection. |
| `TraceContextResolver` | Resolves/preserves valid W3C `traceparent` headers even when no `ActivityListener` is installed. |
| `MessagingTelemetry` | Shared `ActivitySource` (`Orbit.Messaging`) and publisher/outbox `Meter` (`Orbit.Messaging`). |

### Outbox Worker (`Orbit.Worker.Outbox`) — ORB-006
| Type | Purpose |
|---|---|
| `OutboxPublisherOptions` | `BatchSize`, `PollInterval`, `MaxBatchDuration`, per-schema exponential backoff (`InitialBackoff`, `MaxBackoff`, `BackoffJitterFactor`). |
| `OutboxSchemaRegistration` | Registers a module's `(Module, Schema, IDbConnectionFactory)` for polling. |
| `OutboxBatchProcessor` | Polls `outbox_messages` using `FOR UPDATE SKIP LOCKED`, publishes with confirms, marks `processed_at`, isolates per-row vs. broker-wide failures. |
| `OutboxPublisherWorker` | `BackgroundService` sweeping registered schemas with per-schema bounded exponential backoff (never holding DB locks during backoff). |

### Infrastructure Consumer (`Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer`) — ORB-007
| Type | Purpose |
|---|---|
| `RabbitMqConsumerOptions` | `PrefetchCount`, `MaxConcurrency`, `HandlerExecutionTimeout`, `DatabaseCommandTimeout`, `PublishConfirmTimeout`, `GracefulDrainTimeout`, recovery backoff, `ValidateHandlersOnStartup`, `ValidateTopologyOnStartup`, `RetryStages`. |
| `ConsumerQueueRegistration` | Binds a quorum queue to a module schema in `EfCore` (`ForEfCore<TDbContext>`) or `Dapper` (`ForDapper`) mode with explicit `RoutingKeys`. |
| `ConsumerRegistrationValidator` & `AmqpTopicPatternMatcher` | Fail-fast startup validation enforcing Model A (detects AMQP `*`/`#` wildcard overlaps on the same schema, duplicate queues, mixed modes). |
| `IConsumerTransactionAccessor` | Scoped, non-owning Dapper command executor (`ExecuteAsync`, `QueryAsync`, `QuerySingleAsync`, `QuerySingleOrDefaultAsync`, `ExecuteScalarAsync`) — deliberately hides raw `DbConnection`/`DbTransaction`. |
| `TransactionalInboxGate` | Single-statement `INSERT ... ON CONFLICT (event_id) DO NOTHING`, identity-collision verification (`JsonNode.DeepEquals`), and fresh-connection commit verification. |
| `ConsumerRetryRouter` | Dedicated confirmed publish channel pool forcing `mandatory: true`, header sanitization/bounding, and post-confirm retry/DLQ metrics. |
| `RabbitMqConsumerHost` | `BackgroundService` owning per-delivery DI scopes, single PostgreSQL transactions, `CommitOutcomeUnknown` recovery, `FaultedQueues` suspension, single-owner broker recovery, and cooperative graceful drain. |
| `MessagingConsumerTelemetry` | Consumer metrics on shared `Orbit.Messaging` meter + structured `[LoggerMessage]` logs. |

---

## 3. Broker Topology & RabbitMQ 4.0 Semantics

```mermaid
flowchart LR
  EX["orbit.ordering (Topic, Durable)"] -->|"ordering.order-group-placed"| Q["inventory.on-ordering (Quorum)"]
  Q -.->|"Attempt 1..5 fail -> confirmed publish"| R1["inventory.on-ordering.retry.1s (TTL 1s)"]
  Q -.-> R2["inventory.on-ordering.retry.5s (TTL 5s)"]
  Q -.-> R3["inventory.on-ordering.retry.30s (TTL 30s)"]
  Q -.-> R4["inventory.on-ordering.retry.2m (TTL 2m)"]
  Q -.-> R5["inventory.on-ordering.retry.10m (TTL 10m)"]
  R1 & R2 & R3 & R4 & R5 -.->|"TTL expires (default exchange)"| Q
  Q -.->|"Attempt 6 fail OR Poison -> confirmed publish"| DLX["orbit.dlx (Direct, Durable)"]
  Q -.->|"Broker delivery-limit exhausted (at-least-once)"| DLX
  DLX -->|"routing key = inventory.on-ordering"| DLQ["inventory.on-ordering.dlq (Quorum)"]
```

- **Exchanges:** One durable topic exchange per publishing module (`orbit.<module>`, e.g., `orbit.ordering`, `orbit.payments`), plus one shared direct dead-letter exchange (`orbit.dlx`).
- **Main consumer queues:** Durable quorum queues (`<consumer>.on-<publisher>`) configured with:
  - `x-queue-type = quorum`
  - `x-dead-letter-exchange = orbit.dlx`
  - `x-dead-letter-routing-key = <mainQueue>`
  - `x-dead-letter-strategy = at-least-once`
  - `x-overflow = reject-publish`
- **RabbitMQ 4.0.9 `delivery-limit`:** Starting in RabbitMQ 4.0, leaving `x-delivery-limit` unset enforces a **built-in default `delivery-limit` of `20`** (override via RabbitMQ policy `delivery-limit`). Normal 5-stage retries ACK the original delivery so `x-delivery-count` stays `0`; only repeated `BasicNack(requeue: true)` or unacked channel drops consume the broker limit, after which RabbitMQ safely dead-letters via `orbit.dlx` → `<queue>.dlq`.
- **Retry queues:** Exactly 5 durable quorum queues per consumer queue (`RabbitMqRetrySchedule.Stages`): `.retry.1s`, `.retry.5s`, `.retry.30s`, `.retry.2m`, `.retry.10m`, each dead-lettering via the default exchange (`""`) back to `<mainQueue>`.
- **Topology ownership:** `RabbitMqTopologyInitializer` (ORB-006) and broker deployment policies are the authoritative topology owners. Consumer startup `ValidateTopologyOnStartup` uses `QueueDeclarePassiveAsync` (existence check only — never redeclares queues).

---

## 4. Event Contracts & Type Registry Rules

Event names **must** be stable, lowercase, dot-separated Contracts identifiers matching `^[a-z][a-z0-9-]*(\.[a-z0-9-]+)+$` (e.g., `ordering.order-group-placed`). CLR full names (`Orbit.Modules.Ordering...`), assembly-qualified names, and reflection activation are strictly forbidden.

```csharp
// In Orbit.Modules.Ordering.Contracts (public, zero Domain/Infrastructure refs)
public sealed record OrderGroupPlacedIntegrationEvent(
    Guid OrderGroupId,
    Guid BuyerId,
    decimal TotalMinorUnits,
    string Currency);

// Additive breaking change -> new version registered side-by-side!
public sealed record OrderGroupPlacedIntegrationEventV2(
    Guid OrderGroupId,
    Guid BuyerId,
    long TotalMinorUnits,
    string Currency,
    string? PromoCode);
```

Register explicitly at startup:
```csharp
registry
    .Register<OrderGroupPlacedIntegrationEvent>("ordering.order-group-placed", version: 1)
    .Register<OrderGroupPlacedIntegrationEventV2>("ordering.order-group-placed", version: 2);
```
Duplicate or conflicting `(eventType, version)` registrations fail fast at startup with `InvalidOperationException`.

---

## 5. Complete Worker Wiring & Configuration

### 5.1 `appsettings.json` (never commit secrets — load connection strings via User Secrets / Key Vault / Aspire)

```json
{
  "RabbitMq": {
    "ConnectionString": "amqp://orbit:<secret>@localhost:5672/",
    "Mandatory": true,
    "PublishConfirmTimeout": "00:00:10",
    "ConnectionTimeout": "00:00:10",
    "MaxChannelPoolSize": 16,
    "DeadLetterExchangeName": "orbit.dlx",
    "ClientProvidedName": "orbit-worker"
  },
  "OutboxPublisher": {
    "BatchSize": 50,
    "PollInterval": "00:00:00.250",
    "MaxBatchDuration": "00:00:30",
    "InitialBackoff": "00:00:01",
    "MaxBackoff": "00:00:30",
    "BackoffJitterFactor": 0.2
  },
  "RabbitMqConsumer": {
    "PrefetchCount": 16,
    "MaxConcurrency": 4,
    "HandlerExecutionTimeout": "00:00:30",
    "DatabaseCommandTimeout": "00:00:15",
    "PublishConfirmTimeout": "00:00:10",
    "GracefulDrainTimeout": "00:00:15",
    "RecoveryInitialBackoff": "00:00:00.200",
    "RecoveryMaxBackoff": "00:00:05",
    "ValidateHandlersOnStartup": true,
    "ValidateTopologyOnStartup": true
  }
}
```

### 5.2 Host Registration (`Program.cs`)

```csharp
using Microsoft.Extensions.Hosting;
using Orbit.BuildingBlocks.Application.Messaging;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Consumer;
using Orbit.BuildingBlocks.Infrastructure.Messaging.Publisher;
using Orbit.Worker.Outbox;

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// IMPORTANT: Host ShutdownTimeout MUST be >= GracefulDrainTimeout + 5s cleanup buffer!
// Kubernetes terminationGracePeriodSeconds must be > HostOptions.ShutdownTimeout (e.g. >= 35s).
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(25));

var rabbitOptions = builder.Configuration.GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>()!;
var outboxOptions = builder.Configuration.GetSection(OutboxPublisherOptions.SectionName).Get<OutboxPublisherOptions>()!;
var consumerOptions = builder.Configuration.GetSection(RabbitMqConsumerOptions.SectionName).Get<RabbitMqConsumerOptions>()!;

// 1. Publisher + Topology Provisioner (ORB-006)
builder.Services.AddOrbitRabbitMqPublisher(rabbitOptions);

// 2. Outbox Publisher Worker (ORB-006) — register each module's outbox schema
builder.Services.AddOrbitOutboxPublisherWorker(outboxOptions);
builder.Services.AddOutboxSchema("ordering", "ordering", sp => sp.GetRequiredKeyedService<IDbConnectionFactory>("ordering"));
builder.Services.AddOutboxSchema("inventory", "inventory", sp => sp.GetRequiredKeyedService<IDbConnectionFactory>("inventory"));

// 3. Consumer Host (ORB-007) — register stable Contracts event types
builder.Services.AddOrbitRabbitMqConsumer(consumerOptions, registry =>
{
    registry.Register<OrderGroupPlacedIntegrationEvent>("ordering.order-group-placed", version: 1);
    registry.Register<OrderCancelledIntegrationEvent>("ordering.order-cancelled", version: 1);
});

// 4. Module Queue Registrations (Model A: disjoint routing keys per schema)
builder.Services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForEfCore<InventoryDbContext>(
    queueName: "inventory.on-ordering",
    consumerModule: "inventory",
    schema: "inventory",
    publisherModule: "ordering",
    routingKeys: ["ordering.order-group-placed", "ordering.order-cancelled"]));

builder.Services.AddOrbitConsumerQueue(ConsumerQueueRegistration.ForDapper(
    queueName: "reporting.on-ordering",
    consumerModule: "reporting",
    schema: "reporting",
    publisherModule: "ordering",
    routingKeys: ["ordering.order-group-placed"],
    connectionFactory: reportingConnectionFactory));

// 5. Scoped Integration Event Handlers
builder.Services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, CommitReservationOnOrderPlacedHandler>();

using IHost host = builder.Build();

// Provision RabbitMQ topology idempotently before starting consumers (or in deployment init job)
var topology = host.Services.GetRequiredService<RabbitMqTopologyInitializer>();
await topology.InitializeAsync(
    publisherModules: ["ordering", "inventory"],
    consumerQueues:
    [
        new ConsumerQueueTopology("ordering", "inventory.on-ordering", ["ordering.order-group-placed", "ordering.order-cancelled"]),
        new ConsumerQueueTopology("ordering", "reporting.on-ordering", ["ordering.order-group-placed"])
    ],
    CancellationToken.None);

await host.RunAsync();
```

---

## 6. All Usage Scenarios & Code Examples

### Scenario 1 — Producer Writes Aggregate + Outbox Atomically (Standard Pattern)

Never call `IPublishEndpoint` directly inside a business command handler when event publication must be atomic with database state. Persist an `OutboxMessage` in the same `ModuleDbContextBase` transaction instead:

```csharp
// Inside Ordering command handler (wrapped by UnitOfWorkBehavior):
orderGroup.Place(timeProvider);

string payload = envelopeSerializer.SerializePayload(
    new OrderGroupPlacedIntegrationEvent(orderGroup.Id.Value, orderGroup.BuyerId.Value, orderGroup.Total.Amount, orderGroup.Total.Currency));

dbContext.OutboxMessages.Add(OutboxMessage.Create(
    eventId: Guid.CreateVersion7(),
    type: "ordering.order-group-placed",   // Stable Contracts name!
    version: 1,
    occurredAt: timeProvider.GetUtcNow(),
    correlationId: outboxContext.CorrelationId,
    causationId: outboxContext.CausationId,
    traceParent: TraceContextResolver.ResolveOutgoingTraceParent(Activity.Current, outboxContext.TraceParent),
    aggregateId: orderGroup.Id.Value.ToString("D"),
    aggregateVersion: orderGroup.Version,
    payload: payload));

// UnitOfWork commits OrderGroup + OutboxMessage atomically.
// OutboxPublisherWorker polls with FOR UPDATE SKIP LOCKED, confirms on RabbitMQ, then sets processed_at.
```

> **Outbox Worker Failure Semantics:**
> - **Individual row error** (`UnroutableMessageException`, `MessageSerializationException`, invalid envelope): records `error` on that row, keeps `processed_at IS NULL`, and continues publishing remaining healthy rows in the batch.
> - **Broker-wide error** (`BrokerUnavailableException`, `BrokerNackException`, `PublishConfirmTimeoutException`): commits any already-confirmed rows in the batch, releases DB row locks immediately, and applies per-schema bounded exponential backoff with jitter.
> - **Confirm-then-DB-commit failure:** Row remains `processed_at IS NULL` and is redelivered with the exact same `EventId`; downstream consumer inbox deduplicates it.

---

### Scenario 2 — Direct Publishing via `IPublishEndpoint` (Non-Transactional / Admin Replay)

```csharp
await publishEndpoint.PublishAsync(
    new OrderGroupPlacedIntegrationEvent(orderGroupId, buyerId, 25000, "EGP"),
    new PublishContext(
        Module: "ordering",
        AggregateId: orderGroupId.ToString("D"),
        AggregateVersion: 3,
        EventType: "ordering.order-group-placed",
        Version: 1,
        CorrelationId: correlationId,
        CausationId: causationId),
    cancellationToken);
```

---

### Scenario 3 — EF Core Module Consumer with Cascading Outbox

`RabbitMqConsumerHost` opens the `InventoryDbContext` transaction, acquires the `inventory.inbox_messages` gate, populates scoped `ConsumerOutboxContext` (`CorrelationId`, `CausationId = incoming EventId`, `TraceParent`), invokes the handler, calls `SaveChangesAsync()`, and commits atomically before sending `BasicAck`.

```csharp
internal sealed class CommitReservationOnOrderPlacedHandler(
    InventoryDbContext dbContext,
    TimeProvider timeProvider)
    : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderGroupPlacedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        Reservation? reservation = await dbContext.Reservations
            .SingleOrDefaultAsync(r => r.OrderGroupId == context.Message.OrderGroupId, cancellationToken);

        if (reservation is null)
        {
            // Transient race or missing prerequisite -> throwing triggers 5-stage retry!
            throw new InvalidOperationException($"Reservation for OrderGroup '{context.Message.OrderGroupId}' not found yet.");
        }

        // Mutates aggregate & raises ReservationCommitted domain event.
        // Host calls SaveChangesAsync() -> stages outbox_messages row with inherited CorrelationId/CausationId/TraceParent,
        // then commits inbox + reservation + outbox in ONE PostgreSQL transaction!
        reservation.Commit(timeProvider);
    }
}
```

---

### Scenario 4 — Dapper Vertical-Slice Consumer (Compile-Time-Safe `IConsumerTransactionAccessor`)

Vertical-slice modules (`Reporting`, `Notifications`, `Reviews`) use `ConsumerQueueRegistration.ForDapper(...)` and execute SQL strictly through `IConsumerTransactionAccessor` (which exposes **no** raw `DbConnection` or `DbTransaction` so handlers cannot commit, roll back, or dispose the host transaction):

```csharp
internal sealed class RecordGmvOnOrderPlacedHandler(IConsumerTransactionAccessor tx)
    : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public Task HandleAsync(
        ConsumeContext<OrderGroupPlacedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        string sql = $"""
            INSERT INTO "{tx.Schema}".daily_gmv_snapshots (bucket_date, currency, gross_minor_units, order_count)
            VALUES (@BucketDate, @Currency, @Amount, 1)
            ON CONFLICT (bucket_date, currency)
            DO UPDATE SET gross_minor_units = daily_gmv_snapshots.gross_minor_units + EXCLUDED.gross_minor_units,
                          order_count = daily_gmv_snapshots.order_count + 1;
            """;

        return tx.ExecuteAsync(
            sql,
            new
            {
                BucketDate = DateOnly.FromDateTime(context.OccurredAt.UtcDateTime),
                context.Message.Currency,
                Amount = context.Message.TotalMinorUnits
            },
            cancellationToken: cancellationToken);
    }
}
```

---

### Scenario 5 — Mixed EF Core + Dapper Inside One Atomic Transaction

In `ConsumerQueueRegistration.ForEfCore<TDbContext>`, `IConsumerTransactionAccessor` is automatically attached to the **exact same underlying `DbConnection` and `DbTransaction`** as `TDbContext`:

```csharp
internal sealed class MixedEfAndDapperHandler(
    InventoryDbContext dbContext,
    IConsumerTransactionAccessor tx)
    : IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>
{
    public async Task HandleAsync(
        ConsumeContext<OrderGroupPlacedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        // 1. EF Core aggregate write
        StockItem item = await dbContext.StockItems.FirstAsync(cancellationToken);
        item.ConfirmAllocation(1);

        // 2. Dapper atomic write in the EXACT same PostgreSQL transaction
        await tx.ExecuteAsync(
            $"""INSERT INTO "{tx.Schema}".stock_audit_log (id, event_id, delta) VALUES (@Id, @EventId, -1);""",
            new { Id = Guid.CreateVersion7(), context.EventId },
            cancellationToken: cancellationToken);

        // If anything throws before CommitAsync, BOTH EF Core + Dapper + inbox roll back together!
    }
}
```

---

### Scenario 6 — Multiple Handlers in One Module Pipeline (Model A)

Registering multiple `IIntegrationEventHandler<TEvent>` implementations for the same module queue runs them **sequentially inside the same single PostgreSQL transaction**:

```csharp
services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, CommitReservationHandler>();
services.AddScoped<IIntegrationEventHandler<OrderGroupPlacedIntegrationEvent>, UpdateInventoryCountersHandler>();
```
- If both succeed: inbox + Handler 1 + Handler 2 commit atomically.
- If Handler 2 throws: inbox + Handler 1 + Handler 2 **all roll back together** and retry cleanly.

---

### Scenario 7 — Handling Stale / Out-of-Order Events (`AggregateVersion`)

```csharp
internal sealed class SyncProductListingHandler(IConsumerTransactionAccessor tx)
    : IIntegrationEventHandler<ProductChangedIntegrationEvent>
{
    public Task HandleAsync(
        ConsumeContext<ProductChangedIntegrationEvent> context,
        CancellationToken cancellationToken)
    {
        // Guard against out-of-order redelivery using AggregateVersion from ConsumeContext:
        string sql = $"""
            UPDATE "{tx.Schema}".product_read_copies
            SET title = @Title,
                last_aggregate_version = @AggregateVersion
            WHERE product_id = @ProductId
              AND last_aggregate_version < @AggregateVersion;
            """;

        return tx.ExecuteAsync(
            sql,
            new
            {
                context.Message.ProductId,
                context.Message.Title,
                context.AggregateVersion
            },
            cancellationToken: cancellationToken);
    }
}
```

---

### Scenario 8 — Handling Domain `Result.Failure` & Prohibiting `IUnitOfWork` (CRITICAL!)

`IIntegrationEventHandler<TEvent>.HandleAsync` returns `Task`. Because the host calls `dbContext.SaveChangesAsync()` and `CommitAsync()` if `HandleAsync` returns normally:

```csharp
// CORRECT: Validate Result BEFORE mutating tracked EF entities, or throw to force full rollback!
public async Task HandleAsync(ConsumeContext<OrderGroupPlacedIntegrationEvent> context, CancellationToken ct)
{
    StockItem item = await dbContext.StockItems.SingleAsync(x => x.Sku == context.Message.Sku, ct);

    Result result = item.TryCommitReservation(context.Message.OrderGroupId, timeProvider);
    if (result.IsFailure)
    {
        // Permanent business violation -> route directly to DLQ and roll back inbox + any changes!
        throw new NonRetryableIntegrationEventException("invalid_reservation_state", result.Error.Description);
    }
}

// FORBIDDEN (will fail closed as HandlerTransactionViolation and suspend the queue!):
// - await unitOfWork.BeginTransactionAsync(ct);   // NEVER invoke EfUnitOfWork inside a consumer!
// - await dbContext.Database.CommitTransactionAsync(ct);
// - Mutating EF entities, encountering Result.Failure, and returning normally without throwing!
```

---

### Scenario 9 — Failure Classification Matrix (Retry vs. Poison DLQ vs. Queue Suspension)

| Failure Condition | Classification | DB State | Broker Action | Retry Budget | Queue State |
|---|---|---|---|---|---|
| Handler throws transient exception / timeout | **Retryable Business** | Rolled back & disposed first | Confirmed `mandatory=true` publish to `.retry.<stage>` (`retryCount = 0..4`) or `orbit.dlx` (`retryCount == 5`), then `BasicAck` | Consumes 1 of 5 retries (6 total normal attempts) | Running |
| `MalformedJson`, `InvalidEnvelope`, `UnknownEventType`, `UnsupportedEventVersion`, `PayloadDeserializationFailed`, `InvalidRetryMetadata`, `NonRetryableIntegrationEventException` | **Poison / Non-Retryable** | Rolled back (if opened) | Confirmed `mandatory=true` publish directly to `orbit.dlx` → `<queue>.dlq` preserving raw body bytes + sanitized headers, then `BasicAck` | 0 retries | Running |
| `MissingHandler` (runtime), `HandlerTransactionViolation`, `EventIdentityCollision` | **Critical Infrastructure / Invariant** | Rolled back (if still open) | `BasicNack(requeue: true)` — **NEVER drains valid events to DLQ!** | Unchanged | **Suspended** (`FaultedQueues[queue] = reason`); other queues keep running |
| `CommitAsync` throws (`CommitOutcomeUnknown`) | **Ambiguous Commit** | Failed conn disposed; fresh conn queries `inbox_messages` | `VerifiedMatch` → `BasicAck` (`commit_verified`); `NotFound` or DB down → backoff + `BasicNack(requeue: true)`; mismatch → suspend | **0 retries consumed** | Running (or Suspended on collision) |
| `BasicAckAsync` throws after DB commit | **Transport ACK Failure** | Already committed | Channel recovers; redelivery hits inbox duplicate gate and ACKs cleanly | 0 retries | Running (self-heals) |
| Retry / DLQ publish fails (unroutable, NACK, confirm timeout, disconnect) | **Transfer Failure** | Already rolled back (zero locks held) | Bounded backoff → `BasicNack(requeue: true)`; `retries`/`dlq` metric **not** incremented | Unchanged (bounded by RabbitMQ 4.0 `delivery-limit = 20`) | Running |
| Host shutdown (`stoppingToken`) | **Graceful Shutdown** | Active tx finishes within `GracefulDrainTimeout`; timed-out tx cooperatively rolls back | `BasicCancel` stops new deliveries; unstarted/aborted deliveries requeued cleanly | **0 retries consumed** | Stopping cleanly |

---

### Scenario 10 — External Non-Transactional Side Effects (Paymob, Couriers, Email)

Because PostgreSQL rollback cannot undo an external HTTP call:
1. **Always pass `context.EventId.ToString("D")` as the external API's `Idempotency-Key` header** (or deterministic key derived from `EventId`).
2. **Prefer the Outbox / Hangfire pattern** for slow or flaky external gateways: inside the consumer transaction, write a local intent row (e.g., `NotificationOutbox` or `PaymentDispatch` record) atomically with `inbox_messages`, then dispatch the HTTP call asynchronously with idempotency keys.

---

### Scenario 11 — Startup Fail-Fast Validation Rules

Before subscribing to any queue, `RabbitMqConsumerHost` rejects misconfigurations immediately:
- **Overlapping AMQP bindings on the same schema:** `payments.consumer-a` (`ordering.*`) + `payments.consumer-b` (`ordering.order-placed`) sharing schema `payments` → throws `InvalidOperationException` (prevents silent same-schema suppression under Model A `PRIMARY KEY (event_id)`). Disjoint bindings (`payments.on-ordering` with `ordering.*` + `payments.on-fulfillment` with `fulfillment.*`) are **allowed**.
- **Duplicate queue names** or **mixed EF Core / Dapper modes on the same schema** → rejected.
- **Non-5-stage retry schedules** or invalid suffixes → rejected.
- **EF Core `EnableRetryOnFailure` (`RetriesOnFailure == true`)** on consumer `ModuleDbContextBase` → rejected (conflicts with explicit single-transaction ownership).
- **Missing DI handler** for any registered event matching a queue's routing keys (`ValidateHandlersOnStartup = true`) → rejected before subscribing.
- **Missing broker queues** (`<queue>`, `<queue>.dlq`, or any of the 5 `<queue>.retry.*` queues when `ValidateTopologyOnStartup = true`) → rejected via passive check.

---

## 7. Observability Reference (`Orbit.Messaging`)

Both ORB-006 and ORB-007 instrument via BCL `ActivitySource("Orbit.Messaging")` and `Meter("Orbit.Messaging")` (zero OTel SDK dependencies; exporters & `/health/ready` wired centrally in `ORB-020`).

### 7.1 W3C `traceparent` Continuity
- **Publisher (`messaging.publish`, `ActivityKind.Producer`):** Injects W3C `traceparent` into AMQP `BasicProperties.Headers["traceparent"]` and `envelope.TraceParent` (preserving valid incoming `traceparent` even when no `ActivityListener` is attached).
- **Consumer (`messaging.consume`, `ActivityKind.Consumer`):** Extracts `traceparent` from AMQP headers (handling both UTF-8 `byte[]` and `string`), falling back to `envelope.TraceParent`, links `ParentSpanId` to the producer span, and propagates it into `ConsumeContext.TraceParent` and `ConsumerOutboxContext.TraceParent`.

### 7.2 Metrics Catalog (Meter: `Orbit.Messaging`)

| Instrument Name | Kind | Unit | Low-Cardinality Tags / Notes |
|---|---|---|---|
| `orbit.messaging.published` | Counter | `{message}` | `orbit.messaging.module` |
| `orbit.messaging.publish.failed` | Counter | `{message}` | `orbit.messaging.module`, `orbit.messaging.failure_kind` |
| `orbit.messaging.publish.duration` | Histogram | `ms` | `orbit.messaging.module`, optional `failure_kind` |
| `orbit.outbox.batches.processed` | Counter | `{batch}` | `orbit.messaging.module` |
| `orbit.outbox.rows.failed` | Counter | `{message}` | `orbit.messaging.module`, `orbit.messaging.failure_kind` |
| `orbit.outbox.schema.backoffs` | Counter | `{backoff}` | `orbit.messaging.module` |
| `orbit.messaging.handler.attempts` | Counter | `{attempt}` | `module`, `queue`, `event_type` |
| `orbit.messaging.consumed` | Counter | `{message}` | `module`, `queue`, `event_type`, `outcome` (`processed` \| `duplicate` \| `commit_verified`) |
| `orbit.messaging.duplicates` | Counter | `{message}` | `module`, `queue`, `event_type` |
| `orbit.messaging.failed` | Counter | `{message}` | `module`, `queue`, `event_type`, `category` (`business` \| `poison` \| `infrastructure`) |
| `orbit.messaging.retries` | Counter | `{message}` | `module`, `queue`, `event_type`, `stage` *(incremented only after broker confirm)* |
| `orbit.messaging.dlq` | Counter | `{message}` | `module`, `queue`, `event_type`, `reason` *(incremented only after broker confirm)* |
| `orbit.messaging.transfer.failed` | Counter | `{failure}` | `module`, `queue`, `event_type`, `target_kind`, `failure_kind` |
| `orbit.messaging.commit.unknown` | Counter | `{event}` | `module`, `queue`, `event_type` |
| `orbit.messaging.ack.failed` | Counter | `{failure}` | `module`, `queue`, `event_type`, `ack_phase` *(separate from business tx outcome!)* |
| `orbit.messaging.identity.collisions` | Counter | `{collision}` | `module`, `queue`, `event_type` |
| `orbit.messaging.tx.violations` | Counter | `{violation}` | `module`, `queue`, `event_type` |
| `orbit.messaging.infrastructure.failures` | Counter | `{failure}` | `module`, `queue`, `event_type`, `reason` |
| `orbit.messaging.processing.duration` | Histogram | `ms` | `module`, `queue`, `event_type` |
| `orbit.messaging.transaction.duration` | Histogram | `ms` | `module`, `queue`, `event_type` |
| `orbit.messaging.inflight` | UpDownCounter | `{message}` | `module`, `queue` |

### 7.3 Structured Log Event IDs
- **3001–3004:** Publisher connection, topology initialization, confirmed publishes, publish failures (`MessagingLog`).
- **3101–3105:** Outbox batch budget, individual/broker failures, schema backoff (`OutboxWorkerLog`).
- **3201–3217:** Consumer start, channel close/recovery, broker cancel, duplicates, commits, retries, DLQ, transfer failures, ACK failures, graceful shutdown/drain timeout, `CommitOutcomeUnknown` verification, and `LogLevel.Critical` queue suspension (`ConsumerLog`).

---

## 8. DLQ Headers & Operational Runbook

Every message routed to `<queue>.dlq` preserves the exact original raw body bytes (even for malformed non-JSON) and attaches sanitized, length-bounded headers:
- `x-orbit-retry-count` (`int`, 0..5)
- `x-orbit-failure-reason` (stable code: `retries_exhausted`, `malformed_json`, `invalid_envelope`, `unknown_event_type`, `unsupported_event_version`, `payload_deserialization_failed`, `invalid_retry_metadata`, or custom `NonRetryableIntegrationEventException.ReasonCode`)
- `x-orbit-last-error` (sanitized, max 512 chars, control chars stripped)
- `x-orbit-last-error-type` (exception type name, max 128 chars)
- `x-orbit-failed-at` (UTC ISO-8601)
- `x-orbit-original-queue` & `x-orbit-original-routing-key`
- `traceparent` (preserved W3C trace context)

### 8.1 Recovering a Suspended Queue (`FaultedQueues`)
1. Alert fires on `LogLevel.Critical` (`EventId 3215`) or `orbit.messaging.infrastructure.failures > 0`.
2. Inspect `RabbitMqConsumerHost.FaultedQueues[queue]` and logs (`missing_handler`, `handler_transaction_violation`, or `event_identity_collision`). Note that other healthy queues continue processing normally, and the faulted channel is already disposed so broker recovery will not resubscribe it.
3. Remediate root cause (deploy missing DI handler, fix rogue `IUnitOfWork`/transaction code, or investigate colliding `EventId` producer).
4. **Restart the worker process** to clear suspension and resume processing the preserved messages from the quorum queue.

### 8.2 Replaying Dead Letters
1. Inspect `<queue>.dlq` headers (`x-orbit-failure-reason`, `x-orbit-last-error`, `event_id`).
2. Fix the downstream bug or schema mismatch.
3. Re-publish to `<queue>` resetting `x-orbit-retry-count` to `0` (preserving `EventId` so inbox deduplication stays intact). *(Audited Admin DLQ replay UI/tool is deferred to a future ops task.)*

---

## 9. Writing Messaging Tests (Testcontainers Best Practices)

1. **Share collection fixtures:** Use `[Collection(MessagingPublisherTestSuite.Name)]` to reuse `PostgresFixture` + `RabbitMqFixture` across tests.
2. **Isolate schemas & queues:** Generate an 8-char GUID suffix per test (`$"inv_{suffix}"`) for schema, module, queue, and event names.
3. **Deterministic startup:** Always `await host.StartAsync(ct); await host.WaitUntilReadyAsync(ct);` before publishing — never use `Task.Delay` to guess consumer readiness.
4. **Short retry TTLs:** Override both the declared test retry queues (`DeclareFastTopologyAsync`) AND `RabbitMqConsumerOptions.RetryStages` with short TTLs (e.g., `50–90 ms`, keeping all 5 stages).
5. **Assert persisted PostgreSQL rows:** Always assert actual `inbox_messages`, business tables, and `outbox_messages` rows — never rely solely on in-memory handler counters.

---

## 10. Production Readiness Timeline (When to Complete the Follow-Up Backlog)

| Milestone | What Is Needed | Why Then? |
|---|---|---|
| **Now (Sprints 1–8 — Module Dev)** | **Nothing else on ORB-006/007.** Move straight to `ORB-033` (Hangfire) and core modules (`Identity`, `Catalog`, `Inventory`, `Pricing`, `Ordering`, `Payments`). | All 54 consumer tests + 226 solution tests pass; core invariants are proven and unblocked for module development. |
| **Pre-Beta / Staging Hardening (Right after `ORB-020` OTel + Core Checkout/Payments Sagas)** | **Complete Gate A (mandatory before live money):**<br>• Scenarios 1–5 & 8 of [messaging-resilience-followup.md](file:///e:/CS/Projects/AI/Antigravity/orbit-market/docs/plans/messaging-resilience-followup.md) (ambiguous commit `NotFound`/DB-outage, real RabbitMQ container restart, broker cancel, DLQ unavailable, digest-pinned RabbitMQ image).<br>• Wire `FaultedQueues` into `/health/ready` (`ORB-020`).<br>• Ship DLQ replay script/admin tool + inbox retention policy (longer than max replay window). | Real checkout, escrow, and inventory sagas are live in staging and ready for real chaos/failure verification before accepting live EGP payments. |
| **Pre-Peak / Multi-Replica MENA Scale (R1.5 / R2)** | **Complete Gate B:**<br>• Scenarios 6–7 of [messaging-resilience-followup.md](file:///e:/CS/Projects/AI/Antigravity/orbit-market/docs/plans/messaging-resilience-followup.md) (concurrent EF Core outbox isolation under load, Kubernetes `terminationGracePeriodSeconds` non-cooperative handler drill).<br>• Persistent per-row outbox retry scheduling (`attempt_count`, `next_attempt_at`, poison-row isolation) if high-volume outbox starvation ever appears. | Relevant once multiple worker replicas and high MENA flash-sale throughput are running in production. |
