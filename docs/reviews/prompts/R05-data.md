# R05-data: Data and persistence
Reasoning: High. Data problems are the hardest to fix after launch.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: migrations, schemas, roles, queries.
Check: one schema and one database role per module with least privilege (read deploy/postgres scripts); migrations are expand-contract and reversible; indexes for every hot query (list the queries and the index that serves each); constraints (ledger balance, uniqueness, foreign keys inside a schema only); xmin concurrency use; timestamptz and UTC; decimal and money columns; large table plans (partitioning, retention for outbox and ledger); Dapper SQL review (parameters, SELECT *, N+1, unbounded queries, offset paging); transaction scope and isolation; connection pool settings; backup, point-in-time recovery and restore evidence.

Write docs/reviews/reports/R05-data.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
