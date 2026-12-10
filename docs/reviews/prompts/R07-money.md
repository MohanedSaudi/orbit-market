# R07-money: Payments and financial integrity
Reasoning: High. Money errors are Blockers.

```
Follow docs/reviews/00-review-charter.md. You are the independent reviewer (read-only).
Start with the newest folder in docs/reviews/evidence/. Do not trust earlier agents' reports.
Scope: Payments module and everything that moves money (Ordering totals, Pricing allocation, Ads wallet).
Check: authorize, capture, void, refund state machines; capture strategy per payment rail (ADR-0017); double-entry ledger (balanced entries, immutability, reversal only), escrow release, commission snapshot and rounding, refund of discounted lines and proportional commission reversal, payout batches with four-eyes approval, bank detail change protection, reconciliation job, provider webhooks (signature, dedupe, ordering), idempotency keys toward the provider, currency and tax fields, concurrent refund attempts, negative balances, ad wallet debit under concurrency.
Try to produce a double refund, a double capture and an unbalanced entry by reading, and describe the failing test you would write for each (do not add code to the solution). Report which tests exist.

Write docs/reviews/reports/R07-money.md using docs/reviews/templates/review-report-template.md and append your findings to docs/reviews/findings-register.csv (do not edit existing rows). Modify no other file.
End with: top 5 risks, what you could not verify, and what you need from me.
```
