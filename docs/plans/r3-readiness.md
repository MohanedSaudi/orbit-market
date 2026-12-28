# Release 2 Retrospective, Architecture Closure & Release 3 Readiness Brief

**Task:** `ORB-122` · **Module:** Platform · **Scope:** Clean handoff from Release 2 (Egypt full marketplace) to Release 3 (MENA multi-currency expansion, Egypt COD & ETA e-invoicing, search scale gate).
**Basis:** `docs/spec/00-overview.md`, `docs/spec/01-architecture-rules.md`, `docs/spec/07-decisions.md`, `docs/plans/reconciled-plan.md`, and verified R2 gate reports (`ORB-118`–`ORB-121`).

---

## 1. Release 2 Post-Launch Retrospective

### 1.1 Shipped R2 Scope (`ORB-076`–`ORB-122`)
- **Commercial & Growth:** Promotions engine (Specification/Strategy in `Pricing.Domain`), category commission rates, vendor tiers/Pro plans, sharded-bucket flash sales (`US-INV-03`), returns & disputes (`US-ORD-05`), verified buyer reviews, and Ads Manager I/II with local atomic wallet/budget debits and hourly batched `AdSpendSettled` ledger rollups (`AR-07`).
- **Finance, Ops & Scale:** Automated four-eyes `PayoutBatch` (`US-PAY-04`) with step-up MFA + fail-closed Redis (`503`), support impersonation with audit banner, Reporting Ads projections & AR/EN promo/ad alerts (`ORB-118`), expand-contract monthly table partitioning (`orders`, `ledger_entries`, `outbox` per `ADR-0018`), dedicated Hangfire `orbit_jobs` PostgreSQL DB, R2 k6 20k RPS MENA peak load suite (`ORB-119`), Playwright AR/EN + WCAG 2.2 AA regression suite (`ORB-120`), and R2 production runbooks (`ORB-121`).

### 1.2 Verified R2 Gate Metrics & Post-Launch Live Telemetry Baseline
Pre-cutover engineering gates are verified; live production columns must be populated during the 14-day post-launch observation window before R3 kickoff.

| Metric / Gate | Target (Spec / ADR) | R2 Pre-Cutover Verified | Live Post-Launch (T+14d) | R3 Action Trigger |
|---|---|---|---|---|
| Fast + Architecture Tests | 100% pass, 0 warnings | **1,498 / 1,498** (`-warnaserror`, `ORB-121`) | CI green on `main` | Any boundary/warning regression |
| Contract Drift (OpenAPI / AsyncAPI) | 0 breaking diffs | **2 / 2** drift tests green (`ORB-121`) | Tracked per release | Version bump + dual-publish |
| E2E & WCAG 2.2 AA (AR RTL / EN) | 0 critical/serious | **24 / 24** passed (`ORB-120`, 2 a11y fixes) | Synthetic canary | Block release on axe failure |
| Peak Read Burst & Cache Hit | 5k→20k RPS, p95 `<150 ms`, >70% CDN/Redis | Suite validated (`ORB-119` `burst-read.js`) | *Pending live telemetry* | Scale CDN/read replicas |
| Search Query Latency & Catalog Size | p95 `≤120 ms`, `≤500k` SKUs (`ADR-015`) | R1/R2 normalized Arabic FTS + `pg_trgm` | *Pending live telemetry* | Trigger Section 6 search cutover |
| Flash Sale & Ads Concurrency | `0` oversell, `0` budget/wallet overrun, ads p95 `<30 ms` | Contract & negative fault tests green (`ORB-119`) | *Pending live telemetry* | Re-tune shard count / rollup cadence |
| Checkout Soak & Logout / Reporting SLA | Checkout `<2 s`, writes `<400 ms`, logout `<5 s`, reports `≤60 s` | 4 h soak script validated (`ORB-119`); `orbit_jobs` isolated (`ORB-121`) | *Pending live telemetry* | Tune PgBouncer / partition retention |
| Durability & DR | RPO `≤5 m`, RTO `≤30 m` | PITR & Redis/RabbitMQ chaos verified | Next quarterly drill | Re-verify per MENA region |

### 1.3 Lessons Learned & R2 Carry-Over Items
- **What worked well:** Single-session `≤300 LOC` task cards + `verify-pr.mjs` deterministic gates kept solo-dev review queues predictable; ACL adapters isolated regional payment/courier quirks; automated axe-core checks (`ORB-120`) caught real ARIA/contrast defects before launch; Hangfire `orbit_jobs` DB isolation (`ADR-0018`) protected OLTP checkout/ledger IOPS.
- **Carry-over backlog items (small, low-risk, schedule in R3 Sprint 0):**
  1. Add `PromotionBudgetExhaustedIntegrationEvent` in `Pricing.Contracts` so `Notifications` alerts on promotion (not only coupon) budget depletion (`ORB-118`).
  2. Emit order-to-ad attribution event to populate `AttributedRevenueMinorUnits` / live `Roas` in `Reporting` (`ORB-118`).
  3. Include `CampaignId` on `PlacementExpiredIntegrationEvent` if campaign-level expiry analytics are required (`ORB-118`).
  4. Harden `AuctionEngineTests.ClickTokenSigner_*` against wall-clock sensitivity using fake `TimeProvider` (`ORB-119`).

---

## 2. Architecture Review Closure (`AR-01`–`AR-15` & `ADR-001`–`ADR-018`)

All 15 architecture review findings from `docs/plans/reconciled-plan.md` §2 are closed across `docs/spec/`, `ADR-0017`/`ADR-0018`, and automated verification:

| Finding(s) | Priority | Resolution Closed in R1/R2 | Enforced By |
|---|---|---|---|
| **AR-01** | High | Refunds trigger exclusively on `ReturnCompleted` (removed duplicate `ReturnReceived` trigger) | `Ordering`/`Payments` contract & integration tests |
| **AR-02, AR-14** | High/Med | Hybrid capture-at-checkout into Escrow for Meeza/wallets (`ADR-0017`), ISO-4217 `Money` exponents, 14% VAT-inclusive `PriceSnapshot`, verified courier phone on `Address`, Cairo CDN | `Money` unit tests, `ADR-0017`, Checkout/Payments tests |
| **AR-03, AR-11** | High/Med | `StartCheckout` sync `PriceCart → ReserveStock → InitiatePayment` returning `202` + 3DS token; async saga + explicit `LatePaymentAuthorized` auto-void | Checkout saga & compensation Testcontainers |
| **AR-04** | High | Internal saga, Hangfire job, and direct ledger-mutation commands removed from HTTP `Presentation/` | `Orbit.ArchitectureTests` + OpenAPI drift test |
| **AR-05** | High | Synchronous Redis `sid`/`not-before` writes (`<5 s` logout SLA), fail-closed `503` on payments/payouts; `SessionRevoked` on outbox for audit | Live Keycloak + Redis security Testcontainers |
| **AR-06, AR-13, AR-15** | High/Med/Low | Module specs & event consumers aligned (`Payments`, `Vendors`, `Catalog`, `Notifications`, `Reporting`), `Fulfillment` `PendingShipment` snapshot, PDPL `OnUserAnonymizedHandler` | AsyncAPI drift test + module consumer suites |
| **AR-07** | High | `Ads` executes atomic per-click local wallet/budget `UPDATE` and publishes hourly `AdSpendSettled` rollups to `Payments` | Ads concurrency tests + `k6/peak-mena/ads-auction.js` |
| **AR-08** | High | Custom immutable Arabic normalizer + `pg_trgm` GIN indexes behind `IProductSearchIndex` (`ADR-015`) | Catalog Arabic search tests + Section 6 triggers |
| **AR-09, AR-10, AR-12** | Med | `Specifications/` & `Discounts/` in `Pricing.Domain`; checkout checks fresh JWT `email_verified`; `US-PAY-04` four-eyes payouts delivered in R2 (`ADR-0018`) | `Orbit.ArchitectureTests` + R2 payout E2E tests |

**ADRs closed & carried forward:** `ADR-001`–`ADR-018` remain valid with zero structural violations. Four deferred items transfer cleanly to R3: **GCC multi-currency** (`SAR`/`AED`/`KWD`), **Egypt COD** (`ASM-02`), **Egypt ETA e-invoicing** (`ASM-03`), and **dedicated search engine cutover** (`ADR-015`).

---

## 3. Release 3 Multi-Currency Rollout (`SAR`, `AED`, `KWD`)

### 3.1 Pricing Strategy Decision (Recommended for `ADR-0019`)
Adopt **explicit currency-scoped `PriceList`s per market** (`EGP`, `SAR`, `AED`, `KWD`) rather than dynamic FX conversion at checkout. FX rates are stored strictly as a read-side reference table for consolidated Finance/Admin `Reporting`.
- **Rationale:** Prevents checkout-to-refund FX drift and customer disputes, enables clean local retail pricing (e.g., `.99 SAR`, `.500 KWD`), preserves `Money`'s strict no-mixed-currency invariant (`07-decisions.md` §3.2), and keeps double-entry ledger balancing exact per currency.

### 3.2 ISO-4217 Minor Units & Module Impact Matrix
`Money` already encodes integer minor units with ISO-4217 exponents: `EGP`/`SAR`/`AED` = **2 decimals** (`100` minor = `1` major); `KWD` (plus future `BHD`/`OMR`) = **3 decimals** (`1000` fils = `1` KWD).

| Module | R3 Multi-Currency Changes (Preserving Schema & Clean Boundaries) |
|---|---|
| **BuildingBlocks.Domain** | Lock ISO-4217 exponent registry (`EGP=2, SAR=2, AED=2, KWD=3, BHD=3, OMR=3`), explicit midpoint rounding helper, and strict currency equality guards on arithmetic/comparisons. |
| **Pricing** | Currency-scoped `PriceList`s, `Coupon` / `Promotion` caps & min-spend per currency, market tax policy table frozen in `PriceSnapshot` (confirm exact GCC VAT rules with local tax counsel: KSA 15%, UAE 5%, Kuwait 0% currently). |
| **Ordering** | Enforce single-currency `Cart` and `OrderGroup` invariant (reject mixed-currency additions with typed `Result` conflict); persist currency on `OrderGroup`, `SubOrder`, `OrderLine`, and shipping snapshots. |
| **Payments** | Per-currency ledger accounts so every `JournalEntry` balances (`debits == credits`) **within one currency** (never mix currencies; introduce explicit FX clearing accounts only if cross-currency payouts are later approved). Add GCC acquirer ACLs (KSA Mada/Apple Pay, UAE cards/Apple Pay, Kuwait KNET), currency-segregated `PayoutBatch`es, country IBAN validation, and per-currency daily reconciliation (`US-PAY-03`). |
| **Ads** | Denominate vendor ad wallets, CPC floors, and daily budgets per store settlement currency; tag `AdSpendSettled` rollups with ISO currency. |
| **Reporting & Web (Nx)** | Partition KPI projections by `currency_code` plus optional EGP/USD consolidated view (`as_of` FX rate); add Storefront market/currency selector and Angular `Intl.NumberFormat` pipes verified for 2- and 3-decimal AR/EN display. |

### 3.3 Phased Rollout Sequence
1. **Stage 0 (Staging Gate):** Enable `KWD` (3-decimal) end-to-end in staging first—if 3-decimal minor units pass checkout, ledger, payout, and UI formatting tests, 2-decimal `SAR`/`AED` carry zero exponent risk.
2. **Stage 1 (`SAR`):** Launch KSA store cohort with Mada/Apple Pay ACL + KSA courier ACL behind country feature flag.
3. **Stage 2 (`AED`) → Stage 3 (`KWD`):** Onboard UAE, then Kuwait with KNET ACL after `SAR` reconciliation runs clean for 14 days.

---

## 4. Egypt Cash on Delivery (COD) Integration Spec (`ASM-02` / `ADR-0020`)

Extends `PaymentMethod` (`Prepaid` | `CashOnDelivery`) prepared in R1 (`ADR-0017`) while preserving all prepaid invariants.

### 4.1 Checkout & Eligibility (`Ordering` + `Pricing`)
- **Pre-checkout eligibility gate (sync, typed `Result`):** Require verified courier phone on `Address`, enforce configurable max COD `OrderGroup` cap (e.g., EGP ceiling) and max active uncollected COD orders per buyer, and block buyers exceeding the refusal / Return-to-Origin (`RTO`) threshold.
- **Pricing:** Optional configurable COD handling fee computed in `IPricingApi.PriceCart` and frozen in `PriceSnapshot` (VAT treatment confirmed with tax counsel).
- **Saga flow:** `StartCheckout` runs sync `PriceCart → ReserveStock → VerifyCodEligibility` and confirms the `OrderGroup` immediately without 3DS gateway redirect, emitting `OrderConfirmed` (`PaymentMethod = CashOnDelivery`).

### 4.2 Courier Cash Collection (`Fulfillment` ACL)
- Pass `CollectAmount` (integer minor units, `EGP`) and buyer verified phone on `CreateShipment`.
- Consume signed, inbox-deduplicated courier webhooks with forward-only `Shipment` transitions:
  - `ShipmentDelivered` + `CashCollected` (amount verified against `CollectAmount`; mismatch raises Ops/Finance alert).
  - `DeliveryRefused` → `ReturnToOrigin` (`RTO`): restock via `Inventory` on physical warehouse receipt, increment buyer refusal counter, and settle outbound/RTO courier fee per vendor tier contract.

### 4.3 Double-Entry Ledger, Reconciliation & Refunds (`Payments`)
- **No unbacked escrow:** Checkout posts **no** cash balance. On `CashCollected`, debit `CourierCashReceivable` and credit `VendorPendingCodEscrow`. On verified courier bank remittance settlement, debit `PlatformBank` / credit `CourierCashReceivable` and reclassify `VendorPendingCodEscrow` → `VendorEscrow` (eligible for `PayoutBatch` after 14-day return window).
- **Daily reconciliation (`US-PAY-03`):** Extend reconciliation job to ingest courier COD settlement files, flagging aging unremitted cash (`>T+N` business days) or short deposits.
- **COD refunds (`ReturnCompleted`):** Because no original card capture exists, route COD refunds to **Store Credit** or **step-up-verified bank/wallet payout** (`US-IAM-05` controls) via a dedicated refund payout queue.

---

## 5. Egypt ETA E-Invoicing & E-Receipt Integration Spec (`ASM-03` / `ADR-0021`)

### 5.1 Mandatory Legal Gate (Recommended Default: Marketplace-Facilitator)
Before writing ETA API code, Egyptian tax counsel must sign off on `ADR-0021`:
- **Recommended default — Marketplace-Facilitator:** Orbit issues **B2B ETA E-Invoices** to vendors for platform commission, subscription, and ad fees; vendors remain Merchant of Record for goods and issue **B2C ETA E-Receipts** (optionally delegated via Orbit's ETA ACL under each vendor's TRN/POS credentials). *Why:* matches Orbit's escrow/commission ledger (`ADR-0010`/`ADR-0017`) and prevents Orbit from recording full marketplace GMV as taxable revenue.
- **Alternative — Merchant-of-Record:** Orbit issues B2C E-Receipts directly for full order totals and self-bills/receives B2B vendor invoices (requires full tax/legal restructuring of ledger accounts).

### 5.2 Architecture & Async Compliance Pipeline
- **Zero checkout coupling:** ETA API calls **never** run on the synchronous checkout path. Implement an isolated ETA ACL adapter (in `Payments`/Finance or a thin vertical-slice `TaxInvoicing` module) consuming `OrderConfirmed`, `EscrowReleased`, `CommissionCharged`, `AdSpendSettled`, and `ReturnCompleted` via RabbitMQ inbox (`AggregateVersion` + idempotent `EventId`).
- **Required master data:** Vendor Tax Registration Number (`TRN`), activity code, and branch ID collected/validated in `Vendors`; GS1/EGS item tax codes in `Catalog`; frozen `GrossAmount`, `DiscountAmount`, `NetAmount`, `TaxRate` (14% Egypt VAT), and `TaxAmount` already stored in `PriceSnapshot`.
- **Document types & signing:** Support Invoice (`I`), Credit Note (`C`, auto-issued on `ReturnCompleted` / fee adjustment), and Debit Note (`D`). Sign B2B payloads via vault-backed HSM / ETA-approved cloud signing service and B2C receipts via ETA POS UUID hash chain; **no signing secrets in code or DB**.
- **Reliability & Ops:** Persist immutable `TaxDocumentSubmission` records (`Pending → Submitted → Valid | Invalid | Rejected`), poll ETA async validation via Hangfire (`orbit_jobs`), route permanent failures to DLQ + Admin Ops remediation screen, and expose ETA UUID + QR code in buyer/vendor `Notifications` and portal order views.

---

## 6. Search-Engine Migration Trigger Metrics (`ADR-015`)

PostgreSQL FTS with custom immutable Arabic normalization (`أ/إ/آ→ا`, `ة→ه`, `ى→ي`, stripped diacritics) + `pg_trgm` GIN indexes behind `IProductSearchIndex` remains the active engine until objective production thresholds are crossed.

### 6.1 Quantitative & Operational Triggers (Tracked in OTel / Grafana)
| Signal | Primary / Secondary | Trigger Threshold | Measurement Window |
|---|---|---|---|
| **Active SKU Count** (`ADR-015`) | **Primary** | `> 500,000` active SKUs | Daily catalog metric |
| **Search API Latency** (`ADR-015`) | **Primary** | `p95 > 120 ms` (30 ms buffer below 150 ms SLO) | 7 consecutive peak-hour windows |
| **Arabic Zero-Result Rate** | Secondary | `> 12%` on normalized queries after synonym tuning | Rolling 7-day search telemetry |
| **DB Read-Replica Saturation** | Secondary | Search queries `> 60%` replica CPU or GIN bloat degrades bulk writes | Peak MENA traffic / flash sales |
| **Multi-Market Faceting** | Secondary | Multi-currency/warehouse dynamic facets breach `p95 > 120 ms` | R3 GCC staging benchmark |

### 6.2 Zero-Downtime Cutover Playbook (Meilisearch / OpenSearch)
1. Implement `MeilisearchProductSearchIndex` (leaner ops for solo/small team) or `OpenSearchProductSearchIndex` (if complex Arabic analyzers/cluster HA required) behind existing `IProductSearchIndex`—zero changes to `Catalog.Domain` or `Presentation`.
2. Backfill index from `Catalog`/`Pricing`/`Inventory` read projections and subscribe a durable RabbitMQ consumer (`catalog.search-indexer`) for near-real-time updates (`ProductPublished`, `PriceChanged`, `StockAvailabilityChanged`).
3. Run 14-day **shadow-read comparison** (latency p95, top-10 relevance overlap, Arabic typo recall) on live traffic without affecting responses.
4. Cut over progressively via country/portal feature flag; keep PostgreSQL FTS hot for 14-day instant rollback.

---

## 7. Release 3 Kickoff Readiness Checklist

| Gate | Owner | Deliverable / Exit Criterion |
|---|---|---|
| **R2 T+14d Telemetry Sign-Off** | Platform / Ops | Fill Section 1.2 live columns; close 4 carry-over items from `ORB-118`/`ORB-119`. |
| **`ADR-0019` Multi-Currency** | Architect + Finance | Approve currency-scoped `PriceList`s, GCC VAT rates, and KSA/UAE/KWD acquirer/courier spikes. |
| **`ADR-0020` Egypt COD** | Product + Finance | Approve COD order/RTO caps, COD fee VAT rule, courier remittance SLA, and refund-to-credit policy. |
| **`ADR-0021` Egypt ETA** | Legal / Tax + Architect | Written Egyptian tax counsel sign-off on Marketplace-Facilitator vs. Merchant-of-Record + signing HSM choice. |
| **R3 Roadmap Scope (`00-overview.md`)** | Product + Eng | Sequence remaining R3 epics after MENA currency/COD/ETA: multi-warehouse, courier marketplace, fraud scoring, recommendations. |
