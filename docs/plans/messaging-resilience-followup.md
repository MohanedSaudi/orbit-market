# Follow-Up Backlog: Messaging Production-Resilience Verification (Post-ORB-007)

**Status:** Open (pre-production release gate — does not reopen ORB-007)
**Parent Task:** ORB-007 (commit `4da6a66`, ADR-0019)
**Scope:** Additional Testcontainers & deployment-level verification scenarios identified during ORB-007 final acceptance.

## High-Priority Production-Resilience Scenarios

1. **Ambiguous commit recovery — inbox record absent (`NotFound`):** Inject `CommitAsync` failure after an actual PostgreSQL server-side rollback; verify fresh-connection lookup returns `NotFound`, delivery is requeued without incrementing `x-orbit-retry-count` or `orbit.messaging.retries`, and subsequent delivery succeeds.
2. **Ambiguous commit recovery — PostgreSQL unavailable during verification:** Inject `CommitAsync` failure while PostgreSQL is unreachable during fresh-connection verification; verify delivery is never ACKed, retry budget is not consumed, and recovery succeeds once PostgreSQL returns.
3. **Actual RabbitMQ container restart during active consumption:** Stop and restart the RabbitMQ Testcontainer (not solely client `IConnection.AbortAsync`) while handlers and retry publications are active; verify single-subscription recovery (`ConsumerCount == 1`), no leaked channels, and idempotent redelivery.
4. **Broker-initiated consumer cancellation:** Trigger server-side consumer cancel (`UnregisteredAsync`, e.g., queue policy/deletion/recreation) during active processing; verify old channel disposal and single-owner re-subscription without duplicate consumers.
5. **Broker dead-letter transfer while DLQ destination is temporarily unavailable:** Verify RabbitMQ 4.0.9 `at-least-once` dead-lettering + `reject-publish` preservation when `<queue>.dlq` is temporarily full or missing/unbound, and subsequent delivery into `<queue>.dlq` once restored.
6. **Concurrent EF Core `ConsumerOutboxContext` isolation:** Execute 3+ simultaneous EF Core deliveries raising cascading domain events with distinct `TraceParent` and `CorrelationId` values; assert every persisted `outbox_messages` row matches its own incoming `EventId` (`causation_id`), `correlation_id`, and `trace_parent`.
7. **Deployment-level non-cooperative handler shutdown verification:** Exercise a handler ignoring `CancellationToken` past `GracefulDrainTimeout + 5s`; verify RabbitMQ channel closes for peer recovery while DB resources are not disposed underneath active handler code and terminate cleanly via `DatabaseCommandTimeout` / process exit.
8. **Reproducible RabbitMQ Testcontainers image pinning:** Pin `RabbitMqFixture` (`rabbitmq:4.0-alpine`) to an explicit patch tag or immutable image digest (e.g., `rabbitmq:4.0.9-alpine@sha256:...`) so CI broker behavior (including `delivery-limit = 20`) cannot drift silently.
