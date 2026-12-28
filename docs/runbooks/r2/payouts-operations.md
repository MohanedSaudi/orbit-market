# Runbook: R2 Automated Four-Eyes Payouts & Disputes Operations

- **Scope:** Automated nightly `PayoutBatch` generation (`US-PAY-04`), four-eyes Finance review and step-up MFA approval, payout failure/hold handling, and chargeback/support-refund impact (`Orbit.Modules.Payments`).
- **Extends:** [R1 Payout & Reconciliation Incident Response](../payout-reconciliation-incident.md).
- **Core Invariants:**
  - Ledger tables (`journal_entries`, `journal_lines`) are **append-only**; never `UPDATE` or `DELETE` posted rows.
  - **Four-eyes separation:** A `PayoutBatch` reviewer and approver must be distinct `Payments.FinanceOfficer` users, and approval requires fresh step-up MFA (`acr` / `max_age`).
  - **Fail-closed Redis:** All payout and finance mutation endpoints return `503 Service Unavailable` if Redis revocation checks are unreachable.

## 1. Nightly Payout Batch Generation (`payments-nightly-payout-batch`)
- **Schedule:** `0 1 * * *` UTC on `orbit-worker` (`orbit_jobs` Hangfire DB). Emits `PayoutBatchBuiltIntegrationEvent`.
- **Inspecting Batches:**
  ```bash
  curl -sS "https://<api-host>/api/v1/payments/payout-batches" \
    -H "Authorization: Bearer $FINANCE_TOKEN"
  ```
- **If the nightly batch did not run or failed:**
  1. Check Hangfire (`/hangfire`) for job `payments-nightly-payout-batch` exceptions and `orbit_jobs` connectivity.
  2. Verify `Payments` outbox lag (`orbit_outbox_oldest_pending_age_seconds <= 30s`) and Redis health.
  3. Re-trigger `payments-nightly-payout-batch` from Hangfire. Double-batching is prevented by per-vendor in-flight batch guards (`ORB-131`), making retries safe; confirm no duplicate `PayoutLine` exists for the same store before proceeding to review.

## 2. Four-Eyes Review & Step-Up MFA Approval Workflow
1. **Reviewer (Finance Officer A):** Inspect batch details (`GET /api/v1/payments/payout-batches/{batchId}`) against trial balance and open disputes, then submit review:
   ```bash
   curl -sS -X POST "https://<api-host>/api/v1/payments/payout-batches/{batchId}/review" \
     -H "Authorization: Bearer $FINANCE_A_TOKEN" -H "Idempotency-Key: $UUID"
   ```
2. **Approver (Finance Officer B — distinct user, fresh step-up MFA):** Approve and dispatch batch:
   ```bash
   curl -sS -X POST "https://<api-host>/api/v1/payments/payout-batches/{batchId}/approve" \
     -H "Authorization: Bearer $FINANCE_B_STEPUP_TOKEN" -H "Idempotency-Key: $UUID"
   ```
   - Emits `PayoutBatchApprovedIntegrationEvent` followed by per-vendor `PayoutSentIntegrationEvent` (or `PayoutFailedIntegrationEvent`).
- **Expected Error Responses & Fixes:**
  - `401 Unauthorized` with step-up hint: Approver must re-authenticate with MFA (TOTP/WebAuthn) via BFF/Keycloak before retrying.
  - `403 Forbidden` / `409 Conflict`: Same user attempted both review and approve, or batch is not in `Reviewed` state; assign a second `Payments.FinanceOfficer`.
  - `503 Service Unavailable`: Redis is degraded—recover Redis first ([Redis Recovery](../redis-rabbitmq-recovery.md)); never bypass fail-closed checks.

## 3. Payout Failures, Cooling-Off Holds & Dispute Deductions
1. **Excluded vendor store (not in batch):** Verify expected business holds before escalating:
   - **72-hour bank-change cooling-off (`US-IAM-05`):** Expected after `PUT /api/v1/payments/vendors/{storeId}/bank-details`; clears automatically after 72 h.
   - **Vendor suspension hold (`VendorPayoutHold`):** Active while store is suspended (`VendorSuspended`); clears only on verified `VendorReinstated`.
   - **Unsettled escrow or below threshold:** Orders must clear the 14-day return window (`ordering-close-return-windows` -> `EscrowReleasedIntegrationEvent`).
2. **Failed bank transfer (`PayoutFailedIntegrationEvent`):**
   - Verify the failed payout reversal (`LedgerReversalPostedIntegrationEvent`) restored the vendor's `AvailableMinorUnits` balance and kept trial balance even.
   - Inspect bank rejection reason (invalid IBAN/account), notify vendor to update bank details (triggers 72 h cooling-off), and let the next nightly batch pick up the eligible balance.
3. **Chargebacks & Support Refunds:**
   - Monitor `/api/v1/payments/disputes/chargebacks` (`ChargebackOpenedIntegrationEvent`, evidence upload `/{chargebackId}/evidence`) and `/api/v1/payments/disputes/support-refunds` (`/{supportRefundRequestId}/decision`). Open disputes hold/offset vendor available balance so disputed funds are not paid out prematurely.

## 4. Daily Reconciliation & Severity-1 Ledger Escalation
1. Run/inspect `payments-daily-reconciliation` (`0 2 * * *` UTC) via `GET /api/v1/payments/reconciliation?currency=EGP` and `GET /api/v1/payments/ledger/trial-balance?currency=EGP`.
2. If `ReconciliationDiscrepancyFoundIntegrationEvent` fires or `totalDebitsMinorUnits !== totalCreditsMinorUnits`:
   - **Halt** pending `PayoutBatch` approvals immediately (`/{batchId}/approve`).
   - Check `payments` consumer DLQ ([DLQ Replay](../dlq-replay.md)) for missed provider webhooks and follow [R1 Payout & Reconciliation Incident Response](../payout-reconciliation-incident.md) for balanced compensating-entry remediation.
