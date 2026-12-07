# Runbook: Redis HA & RabbitMQ Quorum Failover / Chaos Recovery

## Part A — Redis HA Outage & Fail-Closed Recovery
**Architecture behavior (`01-architecture-rules.md`):**
- `Orbit.Bff` stores encrypted OIDC access/refresh tokens in Redis (`redis-orbit-<env>-mena`, Premium 3-AZ, `noeviction`, TLS >= 1.2, Private Endpoint).
- `Orbit.Api` checks revoked `sid` and per-user `not-before` in Redis; **payments, payouts, and admin DLQ replay endpoints fail closed (`503 Service Unavailable`)** if Redis is unreachable.

### Detection
- `/health/ready` on `Orbit.Api`, `Orbit.Worker`, and `Orbit.Bff` returns `503 Unhealthy` on the `redis` check.
- `OrbitCheckoutAvailabilityFastBurn` or `OrbitLoginAvailabilityFastBurn` alerts fire.

### Triage & Recovery Steps
1. Verify Azure Cache for Redis status and Private Endpoint DNS resolution:
   ```bash
   az redis show --resource-group rg-orbit-prod-mena --name redis-orbit-prod-mena --query "{status:provisioningState,port:sslPort}"
   ```
2. Confirm `maxmemory_policy` remains `noeviction` and memory utilization is < 85% (never flush Redis unless security mandates invalidating all active sessions).
3. If a zone failover occurred, Azure Redis Premium promotes the replica automatically; verify AKS pods reconnect cleanly (no manual pod restart needed due to `abortConnect=False`):
   ```bash
   kubectl -n orbit-prod exec deploy/orbit-api -- curl -sf http://localhost:8080/health/ready
   kubectl -n orbit-prod exec deploy/orbit-bff -- curl -sf http://localhost:8080/health/ready
   ```
4. Once `redis` reports `Healthy`, confirm payment/payout endpoints exit fail-closed `503` state and revoke any user sessions queued during outage if needed.

---

## Part B — RabbitMQ 3-Node Quorum Cluster Recovery
**Architecture behavior (`infra/terraform/modules/workloads/main.tf`):**
- Runs as a 3-replica StatefulSet (`orbit-rabbitmq-0..2`) in namespace `orbit-messaging`, spread across 3 AZs with `default_queue_type = quorum` and `cluster_partition_handling = pause_minority`.
- Outbox rows remain safely in each module's PostgreSQL schema (`FOR UPDATE SKIP LOCKED`) until RabbitMQ returns publisher confirms.

### Detection
- `/health/ready` on `Orbit.Api` or `Orbit.Worker` returns `503` on the `rabbitmq` check.
- `OrbitOutboxLagHigh` (`max(orbit_outbox_oldest_pending_age_seconds) > 30`) fires.

### Triage & Recovery Steps
1. Inspect pod and quorum cluster membership:
   ```bash
   kubectl -n orbit-messaging get pods -l app=orbit-rabbitmq -o wide
   kubectl -n orbit-messaging exec orbit-rabbitmq-0 -- rabbitmqctl cluster_status
   kubectl -n orbit-messaging exec orbit-rabbitmq-0 -- rabbitmq-diagnostics check_running
   ```
2. Verify quorum queues have elected leaders and synchronized mirrors:
   ```bash
   kubectl -n orbit-messaging exec orbit-rabbitmq-0 -- rabbitmqctl list_queues name type leader members online
   ```
3. If a single pod is stuck in `CrashLoopBackOff` or `pause_minority` after a network blip:
   - Delete only **one** minority/stuck pod at a time (majority of 2/3 nodes maintains quorum):
     ```bash
     kubectl -n orbit-messaging delete pod orbit-rabbitmq-2
     ```
   - Wait for `orbit-rabbitmq-2` to rejoin `running_nodes` before touching any other node.
4. Confirm `Orbit.Worker` drains accumulated PostgreSQL outbox rows (`orbit_outbox_oldest_pending_age_seconds` drops back <= 5s) and `/health/ready` returns `200 Healthy`.

## Part C — R1 Chaos Verification Checklist (Staging)
1. **Redis fault injection:** Block Redis network or stop local Redis container -> confirm `/health/ready` returns `503` while `/health/live` stays `200`, and payment/admin endpoints fail closed; restore Redis -> confirm automatic recovery with zero pod restarts.
2. **RabbitMQ rolling/node-kill chaos:** Delete `orbit-rabbitmq-1` during checkout load -> confirm quorum queues re-elect leader on remaining 2 nodes, outbox rows publish with zero lost events once node rejoins, and `OrbitOutboxLagHigh` clears.
