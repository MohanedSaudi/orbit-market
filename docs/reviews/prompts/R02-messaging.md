# R02-messaging: Messaging, outbox, inbox, jobs
Reasoning: High. Reliability depends on this layer. Review carefully.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: BuildingBlocks messaging (publisher, consumer, topology, retry, dead-letter, outbox, inbox, idempotency), Hangfire jobs, and how modules use them.
Check: transaction boundaries (aggregate plus outbox in one commit; inbox plus business write in one commit); ack, nack and publish ordering and crash windows; duplicates, reordering and AggregateVersion handling; poison messages and unknown types; inbox uniqueness per handler; retry stages and dead-letter replay; stable event type names (not CLR names); unroutable messages and startup topology; connection and channel handling; graceful shutdown; outbox cleanup and bad-row isolation; job idempotency and clustering; metrics for lag, retries and dead letters.
For each failure mode (broker down, DB down, crash between steps, duplicate, poison) say what happens today, with evidence, and which test proves it or is missing.

Write docs/reviews/reports/R02-messaging.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
