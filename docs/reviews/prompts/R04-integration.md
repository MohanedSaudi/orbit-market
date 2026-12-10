# R04-integration: Cross-module flows and events
Reasoning: High. Where modules meet is where most production bugs hide.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: end-to-end flows.
For every event in docs/spec/03-events.md verify: a publisher exists, a stable event name, a contract type, consumers exist with queue bindings, handlers are idempotent, and a test covers it. List orphans (published, never consumed; consumed, never published) and naming mismatches.
Trace these flows through the code and tests: checkout happy path, every checkout failure, cancel, return and refund, refund after escrow release, escrow release and payout, vendor suspension cascade, session revocation, ad click charging. For each flow say whether an automated test proves it end to end, and where compensation is missing.

Write docs/reviews/reports/R04-integration.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
