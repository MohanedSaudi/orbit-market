# Orbit Market — Release 1 Operational Runbooks

Operational procedures for the Egypt/MENA R1 production topology defined in [ADR-0020](../adr/0020-mena-cloud-infrastructure.md) and `infra/terraform/`.

## R1 Service-Level Targets (`00-overview.md`)
| Area | Target | Alert / Verification |
|---|---|---|
| Availability | 99.95% for Checkout and Login | `OrbitCheckoutAvailabilityFastBurn`, `OrbitLoginAvailabilityFastBurn` |
| Latency | p95 read < 150 ms, write < 400 ms, checkout < 2 s | `OrbitReadLatencyP95Breach`, `OrbitCheckoutLatencyP95Breach` |
| Durability | RPO <= 5 min, RTO <= 30 min, tested PITR restores | `scripts/pitr-restore-drill.mjs` |
| Messaging | Outbox lag <= 30 s, DLQ depth == 0 | `OrbitOutboxLagHigh`, `OrbitRabbitMqDlqNonZero` |

## Runbook Index
| Runbook | When to Use |
|---|---|
| [PITR Database Restore](./pitr-restore.md) | Accidental data loss, bad migration, or corruption in PostgreSQL 18 (`orbit_market`, `orbit_jobs`, `keycloak`) |
| [Automated PITR Restore Drill](./pitr-restore-drill.md) | Scheduled RPO <= 5m / RTO <= 30m proof against Docker WAL or Azure PostgreSQL Flexible Server |
| [Redis & RabbitMQ Failover Recovery](./redis-rabbitmq-recovery.md) | Redis outage (fail-closed payments/BFF sessions) or RabbitMQ 3-node quorum partition / node loss |
| [Dead-Letter Queue (DLQ) Replay](./dlq-replay.md) | `OrbitRabbitMqDlqNonZero` alert firing after 5 retry stages (`1s, 5s, 30s, 2m, 10m`) |
| [Payout & Reconciliation Incident Response](./payout-reconciliation-incident.md) | Trial balance imbalance, daily reconciliation mismatch, cooling-off/suspension payout holds, or manual CSV export errors |

## Topology Quick Reference
- **Namespaces (AKS):** `orbit-prod` (`orbit-api`, `orbit-worker`, `orbit-bff`, `orbit-keycloak`), `orbit-messaging` (`orbit-rabbitmq-0..2`).
- **PostgreSQL 18 HA:** `psql-orbit-<env>-mena` (`ZoneRedundant` HA, 35-day geo-redundant PITR to `qatarcentral`; databases `orbit_market`, `orbit_jobs`, `keycloak`).
- **Redis HA:** `redis-orbit-<env>-mena` (Premium 3-AZ, TLS 1.2+, `noeviction`, Private Endpoint).
- **Health Endpoints:** `/health/live` (liveness) and `/health/ready` (readiness checks PostgreSQL, RabbitMQ, Redis) on `Orbit.Api`, `Orbit.Worker`, and `Orbit.Bff`.
