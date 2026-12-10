# R08-performance: Performance and scalability
Reasoning: Medium. Compare against the NFRs, not feelings.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: hot paths and capacity.
Use the NFR table in docs/spec/00-overview.md. Check: load test scripts and recorded results (k6), caching use and invalidation, N+1 and chatty calls, lock contention (stock, coupon, wallet), connection pools, thread pool and async misuse, outbox and consumer throughput, pagination, payload sizes, front end bundle size and lazy loading. Produce a capacity estimate for the checkout path and the three most likely bottlenecks, each with a measurement to confirm it.

Write docs/reviews/reports/R08-performance.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
