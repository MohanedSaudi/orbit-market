# R09-operations: Observability and operability
Reasoning: Medium. What the on-call person will need at 3 a.m.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: logging, metrics, traces, alerts, health, runbooks, configuration.
Check: structured logs with correlation ids and PII redaction; RED metrics and business metrics; trace propagation across HTTP and RabbitMQ; SLOs and burn-rate alerts; dashboards; liveness and readiness checks and dependency checks; graceful shutdown; resource limits and autoscaling hints; feature flags; configuration and secrets handling per environment; runbooks for outbox lag, dead-letter replay, reservation leak, payout failure, Keycloak and Redis outage. For each missing item give the minimal fix. Use docs/reviews/checklists/production-readiness.md.

Write docs/reviews/reports/R09-operations.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
