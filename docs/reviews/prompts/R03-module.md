# R03-module: Module correctness (run once per module)
Reasoning: High for core, Medium otherwise. Replace <MODULE> with Ordering, Payments, Inventory, Pricing, Identity, Catalog, Vendors, Fulfillment, Ads, Reviews, Notifications, Reporting.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: only module <MODULE>.
Read docs/spec/modules/<MODULE>.md and the stories for it in docs/spec/04-user-stories.md and 06-pricing-promotions-ads.md.
Build a traceability matrix: story or use case, endpoint, handler, aggregate behavior, test. Mark gaps.
Check: aggregate invariants and state machines against the spec; money, rounding and currency; concurrency tactics (conditional updates, xmin, unique constraints); idempotency of commands and consumers; error handling and Result use; authorization policy on every endpoint and resource-level checks; validation; internal commands not exposed over HTTP; events published and consumed versus docs/spec/03-events.md; read side SQL (parameters, own schema only, paging).
List behavior in the code that the spec does not describe.

Write docs/reviews/reports/R03-<MODULE>.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
