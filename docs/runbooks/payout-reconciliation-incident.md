# Runbook: R1 Payout, Trial Balance & Daily Reconciliation Incidents

- **Scope (R1):** Double-entry ledger (`Payments`), daily reconciliation (`PaymentsReconciliationWorkerJob`), vendor bank-detail 72h cooling-off (`US-IAM-05`), suspension holds (`VendorPayoutHold`), and manual weekly payout CSV export (`US-PAY-03` / R1 manual payouts).
- **Core Invariant:** Ledger tables (`journal_entries`, `journal_lines`) are **append-only**. Never `UPDATE` or `DELETE` posted ledger rows in PostgreSQL.

## 1. Trial Balance Imbalance (`totalDebitsMinorUnits != totalCreditsMinorUnits`)
1. Query the authoritative ledger trial balance (requires `Payments.FinanceOfficer` role + healthy Redis):
   ```bash
   curl -sS "https://<api-host>/api/v1/payments/ledger/trial-balance?currency=EGP" \
     -H "Authorization: Bearer $FINANCE_TOKEN"
   ```
   Cross-check Reporting view: `GET /api/v1/reporting/finance/trial-balance`.
2. Verify PostgreSQL trigger/constraint integrity and check recent migrations/deployments (`Payments` schema).
3. If an imbalance is ever detected (severity-1 financial halt):
   - Pause manual payout export (`GET /api/v1/payments/payouts/export`).
   - Escalate to Finance Lead + Backend Owner to identify the offending `JournalEntry` and issue a balanced compensating entry via application code—never via raw SQL edits.

## 2. Daily Reconciliation Mismatch (`GET /api/v1/payments/reconciliation`)
1. Retrieve the latest report (defaults to yesterday UTC if `reportDate` omitted):
   ```bash
   curl -sS "https://<api-host>/api/v1/payments/reconciliation?reportDate=2026-12-06&currency=EGP" \
     -H "Authorization: Bearer $FINANCE_TOKEN"
   ```
2. Check Hangfire dashboard / `orbit_jobs` DB for `PaymentsReconciliationWorkerJob` execution status.
3. Common R1 mismatch causes & actions:
   - **Delayed/missed Paymob webhook:** Check `POST /api/v1/payments/webhooks/provider` logs, inbox table, and `<queue>.dlq`; replay dead-lettered webhook events via [DLQ Replay](./dlq-replay.md).
   - **Late authorization auto-void (`LatePaymentAuthorized`):** Verify `VoidAuthorization` succeeded at Paymob so buyer card hold is released.
   - **Timezone boundary (`UTC` vs `Africa/Cairo` UTC+2/+3):** Confirm report date alignment with Paymob settlement cutoff before escalating as a discrepancy.

## 3. Blocked Vendor Payouts / Manual Export Failures
1. Check why a vendor store is excluded from `GET /api/v1/payments/payouts/export`:
   - **72-hour cooling-off (`US-IAM-05`):** Expected behavior after a step-up MFA bank-detail update; wait for cooling-off expiry.
   - **Suspension hold (`VendorPayoutHold`):** Triggered by `VendorSuspended` (`ORB-069`); holds clear only after legitimate `VendorReinstated` review.
   - **Unsettled escrow:** Orders must pass the 14-day return window (`EscrowReleased`) before entering `AvailableMinorUnits`.
2. If `GET /api/v1/payments/payouts/export` returns `503 Service Unavailable`, check Redis connectivity first ([Redis Recovery](./redis-rabbitmq-recovery.md)) because payout/finance endpoints fail closed when Redis is down.
