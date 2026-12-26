# Plan: R2 Post-Audit Production Remediation (ORB-130–ORB-137)

## Goal
Resolve all Critical (P0), High (P1), and high-impact Medium defects found in the post-ORB-120 full-project audit before executing the Release 2 Production Cutover gate (`ORB-121`), keeping every PR single-stack and `<=300 LOC`.

## Production Architecture Decisions
1. **Checkout Stock & Discount Atomicity (`C-01`, `C-04`):** `StartCheckout` synchronously reserves coupon redemptions and promotion budgets via `IPricingApi` alongside stock reservations, compensating both on payment/commit failure. `Inventory` subscribes to `OrderGroupPlaced` to commit reservations idempotently before the 10-minute TTL.
2. **Multi-Vendor Settlement & Payout Locking (`C-02`, `C-03`, `H-01`, `H-02`, `M-03`):** `DapperPayoutReadRepository` subtracts pending `payout_lines` in active batches (`Built`/`Reviewed`/`Approved`/`Sending`) and `SendPayouts` re-verifies available ledger balance under lock. `Payments` tracks per-`SubOrder` capture/refund state via journal idempotency keys (`cap:shipment-capture:{subOrderId:N}`), debits `EscrowLiability` for pre-settlement vendor-funded support refunds, and honors `MinItemCommissionFeeMinorUnits` on return reversals.
3. **Ad Fraud & Edge Security (`C-05`, `C-06`, `H-06`, `H-07`):** Enforce single-use `(AuctionId, SlotPosition)` consumption, strip client-controlled `SessionId`, configure `ForwardedHeadersMiddleware` on `Orbit.Bff` and `Orbit.Api`, partition registration rate-limiting by client IP, and use a 60s lease TTL for `InProgress` idempotency rows (extending to 24h only on non-transient completion).
4. **Production Cloud & Identity (`C-07`–`C-09`, `H-14`):** Provision `SecretProviderClass` + `ConnectionStrings__*` env mappings, switch `orbit-bff` to internal LB / Front Door Private Link with enabled Private Endpoint NSGs, enforce conditional role-based MFA + `${env.*}` domain parameterization in `orbit-realm.json`, and verify the restored server directly in `pitr-restore-drill.mjs`.

## Task Sequence (Gating `ORB-121`, each `<=300 LOC`)
- **`ORB-130` (`STRONG`):** `Inventory` `OnOrderGroupPlacedHandler` (`CommitReservation`) + synchronous coupon/promo cap reservation & UoW-failure compensation in `StartCheckout` (`C-01`, `C-04`).
- **`ORB-131` (`STRONG`):** `Payments` open-batch payout exclusion + multi-vendor capture/cancel/refund/support-refund escrow accounting + min-fee commission reversal (`C-02`, `C-03`, `H-01`, `H-02`, `M-03`).
- **`ORB-132` (`STRONG`):** `Ads` single-use `ClickToken`, untrusted `SessionId` removal, HMAC IP hash, persisted `QualityScore`, `LIKE` escaping, mandatory prod key & fail-closed wallet revocation (`C-05`, `M-05`, `M-06`).
- **`ORB-133` (`STRONG`):** `Orbit.Bff`/`Orbit.Api` `ForwardedHeaders`, per-IP rate limiting, 60s `InProgress` idempotency lease, active-store guard, `Pricing` & `Reporting` export AuthZ + download endpoint, impersonation fixes (`C-06`, `H-03`–`H-07`, `M-07`).
- **`ORB-134` (`STRONG`):** Terraform `SecretProviderClass`/`ConnectionStrings__*`, internal BFF LB + Private Link + NSGs, WAF/SLO route patterns, Keycloak MFA + `${env.*}` realm URLs, `pitr-restore-drill.mjs` (`C-07`–`C-09`, `H-14`, `M-12`).
- **`ORB-135` (`STANDARD`):** `OrderingApi.HasBuyerDeliveredSkuAsync`, `CompleteReturn` receipt guard, `Catalog` review rating update, `Reporting` R2 projection rebuilder & return/line-cancel sales deltas, `PricingStackingPipeline` remainder precision, PDPL erasure in `Identity`/`Fulfillment` (`H-08`, `H-09`, `M-01`, `M-02`, `M-04`, `M-08`).
- **`ORB-136` (`STANDARD`):** Angular route guards, stateful `Idempotency-Key` across retries in `vendor-portal/ads`, `X-Correlation-Id` interceptor + `BffHttpClient` options, `switchMap`/`takeUntilDestroyed`, runtime MFA URL & multi-currency formatter (`H-10`, `H-11`, `M-11`).
- **`ORB-137` (`STANDARD`):** Fail `ArchitectureFixture` on missing DLLs, enforce missing `AGENTS.md` architecture rules, add `Payments.Application.Tests` & `Fulfillment.IntegrationTests` scaffolds, remove CI `--ignore-exit-code 8`, fix `verify-pr.mjs` & `README.md` (`H-12`, `H-13`, `L-02`–`L-04`).

## Tests to Write First (Red -> Green per Task)
- Post-checkout >10m reservation persistence & concurrent capped-coupon checkout compensation (`ORB-130`).
- Consecutive nightly payout batch exclusion & 2-vendor partial ship/cancel/refund/support-refund ledger balance invariants (`ORB-131`).
- `ClickToken` replay rejection, `%` wildcard escaping, and fail-closed Redis outage tests (`ORB-132`).
- `X-Forwarded-For` per-IP rate-limit isolation, crashed `InProgress` key recovery after 60s, cross-store export/coupon IDOR `403` tests (`ORB-133`).
- `terraform validate`/`terraform test`, `pitr-restore-drill.test.mjs`, R2 projection rebuild parity, Angular guard/retry-key unit specs, and deliberate-violation `Orbit.ArchitectureTests` (`ORB-134`–`ORB-137`).

## Risks & Open Questions
- **Risk:** Adding schema constraints/columns on partitioned or existing tables must follow expand-contract migrations without editing applied migrations (enforced by CI migration-safety gate).
- **Open Questions:** None — all choices follow existing `docs/spec/` invariants and `ADR-0017`/`ADR-0019`.
