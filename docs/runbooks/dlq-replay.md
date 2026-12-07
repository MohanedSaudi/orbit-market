# Runbook: Dead-Letter Queue (DLQ) Inspection & Audited Replay

- **Alert:** `OrbitRabbitMqDlqNonZero` (`sum(rabbitmq_queue_messages_ready{queue=~".*dlq.*"}) > 0`)
- **Retry topology (`01-architecture-rules.md`):** Consumers retry via 5 exponential stages (`1s, 5s, 30s, 2m, 10m`) before routing failed messages to `<queue>.dlq`.

## 1. Identify Affected DLQ & Root Cause
1. List non-empty dead-letter queues in `orbit-messaging`:
   ```bash
   kubectl -n orbit-messaging exec orbit-rabbitmq-0 -- rabbitmqctl list_queues name messages consumers | grep '\.dlq'
   ```
2. Check `Orbit.Worker` Serilog logs (filtering by `MessageId`, `CorrelationId`, `EventType`, `QueueName`) to classify the failure:
   - **Transient downstream fault** (e.g., Paymob timeout, temporary DB lock, resolved bug): safe to replay after fix is deployed.
   - **Poison payload / schema violation**: fix handler or data first; **do not** blind-replay or messages will loop back through all 5 retries to `.dlq`.

## 2. Inspect Sample Message Without Acking
Use RabbitMQ Management UI (port-forwarded from `orbit-rabbitmq-0`) or `rabbitmqadmin` to peek (`ackmode=ack_requeue_true`) without removing messages:
```bash
kubectl -n orbit-messaging port-forward svc/rabbitmq-client 15672:15672
```
Inspect headers: `x-death`, `CorrelationId`, `TraceParent`, `AggregateId`, `AggregateVersion`.

## 3. Execute Audited Replay via Admin API
Never manually copy/delete messages directly in RabbitMQ when the audited endpoint can replay safely. `POST /api/v1/admin/dlq/replay` (`Orbit.Api`):
- Requires `Admin` authorization and passes `RequireFailClosedRevocationCheck()`.
- Validates `queueName` (base queue or `<queue>.dlq`), `maxMessages` (`1..100`, default `10`), and `reason`.
- Resets retry-count headers, publishes back to the base queue with **publisher confirms**, acks the `.dlq` message only after confirm, and records `orbit.admin.dlq.replayed` + structured actor audit logs.

```bash
curl -sS -X POST "https://<api-host>/api/v1/admin/dlq/replay" \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{
    "queueName": "ordering.payment-authorized",
    "maxMessages": 10,
    "reason": "INC-1234: Replay after transient Postgres connection reset"
  }'
```

## 4. Post-Replay Verification
1. Confirm `replayedCount` matches expected messages and `OrbitRabbitMqDlqNonZero` clears.
2. Verify consumer inbox deduplication handled any already-processed `EventId` cleanly without duplicate side effects.
3. Attach the JSON response (`actorId`, `replayedAtUtc`, `replayedMessages`) to the incident ticket.
