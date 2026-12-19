# Production readiness checklist
| Area | Check | Status | Evidence |
|---|---|---|---|
| Reliability | Every external call has timeout, retry with jitter, circuit breaker | | |
| Reliability | Outbox, inbox, retries and dead letters proven with crash tests | | |
| Reliability | Graceful shutdown drains in-flight work | | |
| Reliability | Multi-instance safe (jobs clustered, no in-memory state that matters) | | |
| Data | Migrations tested on a copy of production-size data; rollback plan | | |
| Data | Backup, PITR and a timed restore drill | | |
| Observability | Dashboards for golden signals and business KPIs; SLOs with burn-rate alerts | | |
| Observability | On-call rota, escalation path, runbooks for the top 6 incidents | | |
| Performance | Load test at 1x, 2x and flash-sale burst against the NFRs | | |
| Performance | Capacity plan and autoscaling limits | | |
| Security | ASVS checklist complete; external pen test closed | | |
| Security | Secrets rotation procedure; dependency update policy | | |
| Deployment | Zero-downtime deploy, health gates, automatic rollback | | |
| Deployment | Environments match production (config, versions, data shape) | | |
| Compliance | PII inventory, retention, erasure; audit trail; tax and invoicing decisions implemented | | |
| Business | Support tooling and refund limits; fraud basics; communication templates | | |
| Launch | Feature flags, staged rollout plan, rollback triggers, status page | | |
