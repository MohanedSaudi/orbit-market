# Orbit Market — Release 2 Operational Runbooks

Operational procedures for the **Release 2 (R2)** Egypt/MENA production gate (`ORB-121`), extending the [R1 Runbooks](../README.md) with zero-downtime R2 cutover, Hangfire `orbit_jobs` DB isolation (`D-03` / `ADR-0018`), OpenAPI/AsyncAPI contract-drift checks, R2 Ads billing/auction operations, and R2 Four-Eyes Payouts (`US-PAY-04`).

## R2 Service-Level & Scale Targets (`00-overview.md`, `ADR-0018`)
| Area | Target | Alert / Gate |
|---|---|---|
| Availability | 99.95% for Checkout and Login | `OrbitCheckoutAvailabilityFastBurn`, `OrbitLoginAvailabilityFastBurn` |
| Latency & Peak Scale | p95 read < 150 ms, write < 400 ms, checkout < 2 s; 20k RPS MENA burst (Cairo CDN PoP) | `OrbitReadLatencyP95Breach`, `OrbitCheckoutLatencyP95Breach` |
| Durability & Partitioning | RPO <= 5 min, RTO <= 30 min; monthly partitions pre-created ahead of rollover | `scripts/pitr-restore-drill.mjs`, `persistence-partition-precreate` |
| Messaging & Jobs | Outbox lag <= 30 s, DLQ == 0; Hangfire isolated in `orbit_jobs` (`MaxPoolSize=10`) | `OrbitOutboxLagHigh`, `OrbitRabbitMqDlqNonZero`, `prod_validation.tftest.hcl` |
| API & Event Contracts | Zero breaking drift across HTTP endpoints and RabbitMQ integration events | `OpenApiAndAsyncApiContractDriftTests` |

## R2 Runbook Index
| Runbook | When to Use |
|---|---|
| [R2 Zero-Downtime Deployment, Hangfire Isolation & Contract Gate](./r2-production-deployment.md) | Executing the R2 cutover, verifying `orbit_jobs` DB isolation (`D-03`), running OpenAPI/AsyncAPI contract diff gates, or rolling back safely |
| [R2 Ads Billing, Settlement & Placement Operations](./ads-operations.md) | Diagnosing prepaid ad wallet top-ups, hourly `AdSpendSettled` ledger rollups (`AR-07`), click-fraud/budget jobs, or paid placement bookings |
| [R2 Automated Four-Eyes Payouts & Disputes Operations](./payouts-operations.md) | Operating nightly `PayoutBatch` generation (`US-PAY-04`), four-eyes review/step-up MFA approval, payout failures, and chargeback/refund holds |

## Related R1 Base Runbooks
- [PITR Database Restore](../pitr-restore.md) & [Automated PITR Drill](../pitr-restore-drill.md)
- [Redis & RabbitMQ Failover Recovery](../redis-rabbitmq-recovery.md) & [DLQ Replay](../dlq-replay.md)
- [R1 Payout & Reconciliation Incident Response](../payout-reconciliation-incident.md)
