# Orbit Market — Sprint Plan (Sprints 0 to 13)

**Cadence:** 2-week sprints.
**Developer Capacity:** 20 h/week = 40 h gross/sprint → **32 net h/sprint** after 20% buffer (8 h reserved for unplanned issues). Breakdown: **4 h** sprint ceremonies/planning/demo/retro + **28 h** senior-dev steering, coding critical cores, and PR review.
**Sizing Key (senior-dev steering + review effort; all tasks ≤1 agent session, ~2 h, ≤300 LOC):** `XS` = 1 pt (~1.0 h), `S` = 2 pts (~1.5 h), `M` = 3 pts (~2.5 h), `L` = 4 pts (~3.5 h).

---

## Summary Roadmap

| Sprint | Phase | Committed IDs | Tasks | Points | Planned Dev Hours (incl. 4h ceremonies) | Release Boundary |
|---|---|---|---:|---:|---:|---|
| **Sprint 0** | Foundation & Spike | `ORB-001` – `ORB-010` | 10 | 27 | 26.0 / 32.0 h | — |
| **Sprint 1** | Identity, Security & BFF | `ORB-011` – `ORB-020` | 10 | 29 | 28.0 / 32.0 h | — |
| **Sprint 2** | Vendors & Catalog Authoring | `ORB-021` – `ORB-030` | 10 | 23 | 22.5 / 32.0 h | — |
| **Sprint 3** | Arabic Search, Inventory & Pricing R1 | `ORB-031` – `ORB-040` | 10 | 28 | 27.0 / 32.0 h | — |
| **Sprint 4** | Cart, Checkout Saga & Payments Core | `ORB-041` – `ORB-049` | 9 | 29 | 28.5 / 32.0 h | — |
| **Sprint 5** | Fulfillment, Cancel & Escrow Release | `ORB-050` – `ORB-058` | 9 | 25 | 24.5 / 32.0 h | — |
| **Sprint 6** | Bank Step-Up, Reconcile, Comms & Reports | `ORB-059` – `ORB-067` | 9 | 24 | 23.5 / 32.0 h | — |
| **Sprint 7** | R1 Hardening, QA & MENA Prod Launch | `ORB-068` – `ORB-075` | 8 | 22 | 21.5 / 32.0 h | **RELEASE 1 LIVE** |
| **Sprint 8** | R2 Promotions Engine & Capped Coupons | `ORB-076` – `ORB-083` | 8 | 23 | 22.5 / 32.0 h | — |
| **Sprint 9** | R2 Flash Sales, Partial Cancel, Returns & Disputes | `ORB-084` – `ORB-092` | 9 | 26 | 25.5 / 32.0 h | — |
| **Sprint 10** | R2 Commissions, Tiers, Pro Plan & 4-Eyes Payouts | `ORB-093` – `ORB-100` | 8 | 25 | 25.0 / 32.0 h | — |
| **Sprint 11** | R2 Reviews, Impersonation & Reporting/Comms R2 | `ORB-101` – `ORB-107` | 7 | 19 | 19.5 / 32.0 h | — |
| **Sprint 12** | R2 Ads Wallet, Fixed Placements & PPC Auction | `ORB-108` – `ORB-116` | 9 | 27 | 26.5 / 32.0 h | — |
| **Sprint 13** | R2 Partitioning, 20k RPS Peak & Cutover | `ORB-117` – `ORB-122` | 6 | 18 | 19.0 / 32.0 h | **RELEASE 2 LIVE** |

---

## Sprint 0 — Foundation, Walking Skeleton & Egypt Payment Spike
- **Goal:** Prove the entire modular-monolith technical spine (per-schema PostgreSQL, in-house dispatcher, in-house RabbitMQ outbox/inbox/DLQ, architecture tests, CI, Nx Arabic RTL/English workspace) and settle Egypt payment/VAT capture rules (`ADR-0017`).
- **Committed Tasks:** `ORB-001`, `ORB-002`, `ORB-003`, `ORB-004`, `ORB-005`, `ORB-006`, `ORB-007`, `ORB-008`, `ORB-009`, `ORB-010` (10 tasks | **27 pts** | **26.0 h / 32.0 h net**).
- **Demo:** Live Aspire dashboard booting Postgres 18, RabbitMQ, Redis, Keycloak 26; Testcontainers test proving outbox → RabbitMQ → inbox dedup → DLQ; intentional architecture violation caught by `Orbit.ArchitectureTests`; 3 Nx Angular apps toggling `ar-EG` (RTL) / `en` (LTR).
- **Exit Criteria:** `dotnet build -warnaserror`, `dotnet format --verify-no-changes`, `Orbit.ArchitectureTests`, RabbitMQ round-trip integration tests, and GitHub Actions CI all green; `ADR-0017` signed off.
- **Risks:** Custom RabbitMQ retry/DLQ topology complexity (`ORB-006`–`ORB-007`); mitigate via real Testcontainers tests before moving on.
- **Explicitly NOT in Sprint 0:** Any business module code, Keycloak realm/BFF login flows, Hangfire jobs, HTTP idempotency middleware, cloud IaC.

---

## Sprint 1 — Identity, Security & YARP BFF (Risk-First Auth Slice)
- **Goal:** Deliver production-grade zero-browser-token authentication via Keycloak 26 + YARP BFF, immediate logout (<5 s via Redis), refresh-token reuse detection, MFA enrollment, step-up 401 hints, and end-to-end OpenTelemetry tracing.
- **Committed Tasks:** `ORB-011`, `ORB-012`, `ORB-013`, `ORB-014`, `ORB-015`, `ORB-016`, `ORB-017`, `ORB-018`, `ORB-019`, `ORB-020` (10 tasks | **29 pts** | **28.0 h / 32.0 h net**).
- **Demo:** Guest registers and verifies email via Storefront → BFF → Keycloak (duplicate email shows identical response); buyer enrolls TOTP, opens 2 sessions, revokes 1 and sees immediate rejection (<5 s); rotated refresh token reuse kills the session and raises `SecurityIncidentRaised`; single OTel trace spans BFF → API → Worker.
- **Exit Criteria:** All `US-IAM-01`..`04` and step-up policy (`US-IAM-05` foundation) Testcontainers security tests green against live Keycloak + Redis + Postgres; zero PII in Serilog logs.
- **Risks:** Keycloak 26 back-channel logout & step-up `acr_values` quirks; mitigate by testing against live Keycloak container (`ORB-018`) from Day 2.
- **Explicitly NOT in Sprint 1:** Support impersonation (`US-ADM-01` → Sprint 11), PDPL/GDPR erasure job (`ORB-068` → Sprint 7), Vendor onboarding/Catalog.

---

## Sprint 2 — Vendors Onboarding & Bilingual Catalog Authoring
- **Goal:** Enable prospective vendors to apply with business documents, admins to approve/reject (granting `VendorOwner` role via events), and approved vendors to author/moderate bilingual (Arabic + English) products with variants.
- **Committed Tasks:** `ORB-021`, `ORB-022`, `ORB-023`, `ORB-024`, `ORB-025`, `ORB-026`, `ORB-027`, `ORB-028`, `ORB-029`, `ORB-030` (10 tasks | **23 pts** | **22.5 h / 32.0 h net**).
- **Demo:** Prospective vendor submits application (missing doc returns itemized ProblemDetails) → Admin approves → `VendorOwner` role syncs in Identity → Vendor creates bilingual AR/EN product with variants → Moderator approves → `ProductPublished` lands on RabbitMQ; suspending store hides listings.
- **Exit Criteria:** `US-VEN-01`, `US-VEN-02`, `US-CAT-01` automated tests green; spec contradictions (`ORB-021`) resolved in docs; architecture tests green across 3 modules (`Identity`, `Vendors`, `Catalog`).
- **Risks:** Dynamic category attribute schema modeling; keep `AttributeTemplate` JSONB-validated cleanly in `Catalog.Domain`.
- **Explicitly NOT in Sprint 2:** Faceted search (`US-CAT-02` → Sprint 3), bulk CSV import (defer to R2 unless requested), virus-scanner daemon (server-side re-encode in R1), Vendor tiers/Pro plans (`US-VEN-03..05` → Sprint 10).

---

## Sprint 3 — Arabic/English Search, Inventory Concurrency & Pricing R1 Basics
- **Goal:** Ship sub-150 ms bilingual Arabic/English faceted search, atomic oversell-proof Inventory reservations with 10-min Hangfire expiry, and R1 Pricing basics (EGP VAT-inclusive price lists & frozen snapshots).
- **Committed Tasks:** `ORB-031`, `ORB-032`, `ORB-033`, `ORB-034`, `ORB-035`, `ORB-036`, `ORB-037`, `ORB-038`, `ORB-039`, `ORB-040` (10 tasks | **28 pts** | **27.0 h / 32.0 h net**).
- **Demo:** Buyer searches Arabic spelling variants (`أ/إ/ا`, `ة/ه`) with category/price/brand filters and keyset pagination on Storefront; live concurrency test runs 100 parallel reservations on 1 unit → exactly 1 succeeds, 99 get out-of-stock; advancing fake `TimeProvider` 10 minutes returns stock via Hangfire.
- **Exit Criteria:** `US-CAT-02`, `US-INV-01`, `US-INV-02` Testcontainers concurrency & performance checks pass; Hangfire job host running cleanly.
- **Risks:** Arabic FTS query latency or multi-SKU reservation deadlocks; mitigate with `pg_trgm` GIN indexes (`ORB-031`) and deterministic `SkuId ASC` sorting (`ORB-035`).
- **Explicitly NOT in Sprint 3:** Promotions/coupons (`US-PRC-01..06` → Sprint 8), flash-sale sharded buckets (`US-INV-03` → Sprint 9), Cart/Checkout/Payments.

---

## Sprint 4 — Cart, Multi-Vendor Checkout Saga & Payments Core/Ledger
- **Goal:** Complete the highest-risk commerce slice: guest-to-buyer cart merge, HTTP `Idempotency-Key`, multi-vendor `OrderGroup` checkout saga, Paymob/PSP ACL with signature-checked deduplicated webhooks, and an immutable double-entry PostgreSQL ledger.
- **Committed Tasks:** `ORB-041`, `ORB-042`, `ORB-043`, `ORB-044`, `ORB-045`, `ORB-046`, `ORB-047`, `ORB-048`, `ORB-049` (9 tasks | **29 pts** | **28.5 h / 32.0 h net**).
- **Demo:** Guest adds items from 2 vendors → signs in (cart merges & prices refresh) → clicks Checkout twice with same `Idempotency-Key` → 1 `OrderGroup` created → sandbox 3DS webhook fires twice → ledger posts once, 2 `SubOrder`s created, reservations committed; declined card releases stock.
- **Exit Criteria:** `US-CRT-01`, `US-ORD-01`, `US-PAY-02` integration/concurrency tests green; `BalanceCheckTrigger.sql` rejects unbalanced journal entries; late-auth auto-void test green.
- **Risks:** Saga race between `ReservationExpired` and `PaymentAuthorized`; mitigate with `xmin` concurrency on `OrderGroup` and explicit late-auth void (`ORB-047`, `ORB-048`).
- **Explicitly NOT in Sprint 4:** Fulfillment/shipping, escrow release, pre-pack cancel (`US-ORD-02` → Sprint 5), bank details/reconciliation (`US-IAM-05`, `US-PAY-03` → Sprint 6), Cash on Delivery (`ASM-02`).

---

## Sprint 5 — Order Lifecycle, Pre-Pack Cancel, Basic Fulfillment & Escrow Release
- **Goal:** Close the end-to-end R1 money loop: vendor pick list, packing, pre-pack buyer/vendor cancellation, courier booking & delivery webhooks, 14-day return window closure, and escrow release with R1 single-rate commission.
- **Committed Tasks:** `ORB-050`, `ORB-051`, `ORB-052`, `ORB-053`, `ORB-054`, `ORB-055`, `ORB-056`, `ORB-057`, `ORB-058` (9 tasks | **25 pts** | **24.5 h / 32.0 h net**).
- **Demo:** Vendor opens oldest-first Pick List → confirms & packs → books shipment (captures into Escrow) → courier webhook delivers → fake `TimeProvider` advances 14 days → Hangfire closes window → Escrow releases, R1 commission charges on net goods, and vendor payable balance credits; pre-pack cancel voids/releases stock while post-ship cancel returns 409.
- **Exit Criteria:** `US-ORD-02`, `US-ORD-03`, `US-PAY-01` and full order-to-escrow E2E Testcontainers test (`ORB-057`) green.
- **Risks:** Double-handling capture if Egypt payment rail pre-captured at checkout (`ADR-0017`); make `OnShipmentCreatedHandler` state-aware on `PaymentIntent.Status`.
- **Explicitly NOT in Sprint 5:** Partial line cancel (`US-ORD-04` → Sprint 9), returns/inspection (`US-ORD-05` → Sprint 9), multi-courier marketplace (R3), automated payouts (`US-PAY-04` → Sprint 10).

---

## Sprint 6 — Finance Controls, Notifications & Core Reporting
- **Goal:** Ship operational visibility and financial safety for R1: vendor bank-detail step-up MFA + 72 h cooling-off, daily provider reconciliation, exact as-of trial balance, bilingual email notifications, and near-real-time (<60 s) sales/payout dashboards.
- **Committed Tasks:** `ORB-059`, `ORB-060`, `ORB-061`, `ORB-062`, `ORB-063`, `ORB-064`, `ORB-065`, `ORB-066`, `ORB-067` (9 tasks | **24 pts** | **23.5 h / 32.0 h net**).
- **Demo:** Vendor changes bank details (prompted for step-up MFA, cooling-off active) and views today's dashboard with `as_of` <60 s; Finance runs Trial Balance (debits==credits) and injects a provider report mismatch → Reconciliation raises alert email; bilingual emails fire on onboarding and orders.
- **Exit Criteria:** `US-IAM-05`, `US-PAY-03`, `US-RPT-01`, `US-RPT-02` automated tests green; `Notifications` and `Reporting` vertical slices pass `Orbit.ArchitectureTests`.
- **Risks:** Projection lag exceeding 60 s under bursts; keep Reporting queries indexed and consumers batch-friendly.
- **Explicitly NOT in Sprint 6:** SMS/Push channels (R2), XLSX/PDF exports (`ORB-104` → Sprint 11), four-eyes payout batch approval (`US-PAY-04` → Sprint 10).

---

## Sprint 7 — R1 Hardening, Security/Load QA & MENA Production Launch *(RELEASE 1 BOUNDARY)*
- **Goal:** Harden and launch Release 1 to production in a MENA cloud region with Cairo CDN PoP, passing OWASP ASVS L2 security tests, WCAG 2.2 AA Arabic RTL/English E2E tests, R1 baseline k6 load tests, and a live PITR disaster-recovery drill.
- **Committed Tasks:** `ORB-068`, `ORB-069`, `ORB-070`, `ORB-071`, `ORB-072`, `ORB-073`, `ORB-074`, `ORB-075` (8 tasks | **22 pts** | **21.5 h / 32.0 h net**).
- **Demo:** Live staging/prod Arabic RTL & English Playwright run; k6 dashboard showing <150 ms p95 reads and <2 s checkout soak; OWASP/IDOR suite green; live PITR restore completed inside 30 min RTO / 5 min RPO; DLQ audited replay demonstrated.
- **Exit Criteria (RELEASE 1 GATE):** All 20 R1 User Stories green; zero High security findings; zero critical WCAG 2.2 AA issues; OpenAPI/AsyncAPI contract gate green; PITR drill signed off; production monitoring & SLO burn-rate alerts active.
- **Risks:** Load/security findings requiring late fixes; mitigated by booking only 21.5 h / 32 h net (10.5 h explicit slack + 8 h buffer).
- **Explicitly NOT in Sprint 7:** Promotions engine, flash sales, returns, reviews, four-eyes payouts, Ads, table partitioning, 20k RPS peak test (all R2).

---

> ### === RELEASE 1 / RELEASE 2 BOUNDARY (Week 16) ===
> **Release 1 live in Egypt (EGP):** Secure Identity/BFF, Vendor Onboarding, Bilingual Catalog & Arabic Search, Oversell-Proof Inventory, Multi-Vendor Checkout, Escrow & Single-Rate Commission Ledger, Reconciliation, Trial Balance, Basic Fulfillment, Email Notifications, Dashboards, MENA Cloud Production.

---

## Sprint 8 — R2: Vendor-Funded Promotions Engine & Capped Coupons
- **Goal:** Deliver the complete vendor-funded Pricing promotion engine (13 promotion types, stacking/floors/pro-rata minor-unit allocation) and atomically capped coupons (`US-PRC-01..05`).
- **Committed Tasks:** `ORB-076`, `ORB-077`, `ORB-078`, `ORB-079`, `ORB-080`, `ORB-081`, `ORB-082`, `ORB-083` (8 tasks | **23 pts** | **22.5 h / 32.0 h net**).
- **Demo:** Vendor configures BOGO, 2nd-at-50%, and capped coupon `SAVE20` (min 500, max 200); Storefront cart shows exact pro-rata line discounts; concurrency test fires 2,000 parallel redemptions on cap 1,000 → exactly 1,000 succeed.
- **Exit Criteria:** `US-PRC-01`..`05` unit (95%+ domain) and Testcontainers concurrency tests green; all strategies live inside `Pricing.Domain` (`AR-09`).
- **Risks:** Pro-rata rounding drift across multi-line baskets; lock down with property/worked-example tests (`06-pricing-promotions-ads.md` §2.2).
- **Explicitly NOT in Sprint 8:** Return proportional refund (`US-PRC-06` → Sprint 9), flash-sale stock buckets (`US-INV-03` → Sprint 9), Ads.

---

## Sprint 9 — R2: Flash Sales, Partial Line Cancel, Returns & Disputes
- **Goal:** Ship sharded flash-sale inventory with per-buyer limits, partial pre-ship line cancellation, full 14-day return/inspection/proportional-refund flow (resolving `AR-01`), chargeback holds, and support refund limits.
- **Committed Tasks:** `ORB-084`, `ORB-085`, `ORB-086`, `ORB-087`, `ORB-088`, `ORB-089`, `ORB-090`, `ORB-091`, `ORB-092` (9 tasks | **26 pts** | **25.5 h / 32.0 h net**).
- **Demo:** Flash-sale buyer blocked on 3rd unit (limit 2); vendor cancels 1 of 3 lines; buyer requests return on discounted line → courier returns → vendor inspects Good/Damaged → `ReturnCompleted` refunds exact net 225, reverses 22.5 commission, and handles negative vendor balance as receivable.
- **Exit Criteria:** `US-INV-03`, `US-ORD-04`, `US-ORD-05`, `US-PRC-06` integration & concurrency tests green; verified zero double-refund when both `ReturnReceived` and `ReturnCompleted` occur.
- **Risks:** Negative vendor balance edge cases on post-escrow returns; explicitly tested in `ORB-091`.
- **Explicitly NOT in Sprint 9:** Vendor Tiers & Pro plans (`US-VEN-03..05` → Sprint 10), automated payouts (`US-PAY-04` → Sprint 10), Reviews.

---

## Sprint 10 — R2: Category Commissions, Vendor Tiers, Pro Plans & Four-Eyes Payouts
- **Goal:** Deliver dynamic category/tier/plan commission rates (frozen per line at checkout), monthly vendor tier recalculation with 1-month downgrade grace, Pro subscriptions, and four-eyes step-up MFA automated payouts.
- **Committed Tasks:** `ORB-093`, `ORB-094`, `ORB-095`, `ORB-096`, `ORB-097`, `ORB-098`, `ORB-099`, `ORB-100` (8 tasks | **25 pts** | **25.0 h / 32.0 h net**).
- **Demo:** Monthly tier job upgrades qualifying vendor and grants 1-month grace warning to declining vendor; Pro vendor's new order freezes Fashion 12% − Silver 1% − Pro 1% = 10% (existing orders untouched); Finance Officer A builds/reviews payout batch (cannot approve), Officer B approves with step-up MFA and dispatches idempotently.
- **Exit Criteria:** `US-VEN-03`, `US-VEN-04`, `US-VEN-05`, `US-PAY-04` domain/security/integration tests green; failed bank transfer restores vendor balance cleanly.
- **Risks:** Race between bank-detail cooling-off update and nightly `BuildPayoutBatchJob`; verify cooling-off re-check inside `SendPayouts` as defense-in-depth.
- **Explicitly NOT in Sprint 10:** Reviews (`US-REV-01` → Sprint 11), Support impersonation (`US-ADM-01` → Sprint 11), Ads (`US-ADS-01..04` → Sprint 12).

---

## Sprint 11 — R2: Verified Reviews, Support Impersonation & Reporting/Comms R2
- **Goal:** Ship verified-buyer product reviews with moderation and rating propagation, dual-audited Support impersonation, async XLSX/PDF report exports, R2 notification consumers, and Arabic RTL Admin Portal parity.
- **Committed Tasks:** `ORB-101`, `ORB-102`, `ORB-103`, `ORB-104`, `ORB-105`, `ORB-106`, `ORB-107` (7 tasks | **19 pts** | **19.5 h / 32.0 h net**).
- **Demo:** Verified buyer submits review (second attempt on same line returns 409) → Moderator approves → PDP & vendor score update; Support agent starts impersonation with mandatory reason → persistent banner shows dual identity, audit stream logs both IDs, and sensitive mutations return 403.
- **Exit Criteria:** `US-REV-01`, `US-ADM-01` integration & security tests green; all 3 Angular portals fully bilingual AR (RTL) + EN.
- **Risks:** Impersonation token leakage or privilege bypass; mitigated by time-boxed BFF impersonation session and strict mutation deny-list (`ORB-103`, `ORB-105`).
- **Explicitly NOT in Sprint 11:** Ads module (Sprint 12), PostgreSQL partitioning & 20k RPS peak load test (Sprint 13).

---

## Sprint 12 — R2: Core Ads Module (Wallet, Fixed Placements & PPC Second-Price Auction)
- **Goal:** Build and integrate the core **Ads** revenue engine: prepaid `AdWallet`, conflict-free fixed banner bookings, PPC second-price auction (`bid × qualityScore`), click-fraud deduplication, atomic daily budgets, batched ledger settlement (`AR-07`), and Catalog sponsored serving.
- **Committed Tasks:** `ORB-108`, `ORB-109`, `ORB-110`, `ORB-111`, `ORB-112`, `ORB-113`, `ORB-114`, `ORB-115`, `ORB-116` (9 tasks | **27 pts** | **26.5 h / 32.0 h net**).
- **Demo:** Vendor tops up `AdWallet`, books homepage banner (second vendor gets 409), creates PPC campaign; Storefront search renders `Sponsored` (`إعلان ممول`) winners; 50 parallel clicks on 1-click daily budget charge exactly 1 second-price click; duplicate session click discarded with 0 charge; hourly settlement posts balanced `AdWalletLiability` → `AdRevenue` journal entry.
- **Exit Criteria:** `US-ADS-01`..`04` concurrency, fraud, and ledger tests green; Catalog degrades gracefully when Ads times out.
- **Risks:** Ads serving latency impacting Catalog search <150 ms p95; enforce tight 30 ms Polly timeout + circuit breaker (`ORB-113`).
- **Explicitly NOT in Sprint 12:** Monthly table partitioning, Ads reporting projections, 20k RPS peak load sign-off (all Sprint 13).

---

## Sprint 13 — R2 Scale Hardening, Partitioning, 20k RPS Peak & Cutover *(RELEASE 2 BOUNDARY)*
- **Goal:** Roll out zero-downtime monthly PostgreSQL range partitioning, complete Ads reporting/alerts, prove 20k RPS MENA peak scalability (Cairo CDN + Redis + sharded flash sales + Ads), run full R2 AR/EN Playwright regression, and execute Release 2 production cutover.
- **Committed Tasks:** `ORB-117`, `ORB-118`, `ORB-119`, `ORB-120`, `ORB-121`, `ORB-122` (6 tasks | **18 pts** | **19.0 h / 32.0 h net**).
- **Demo:** k6 MENA peak report proving 20k RPS burst reads (<150 ms p95), flash-sale drop with 0 oversells, and Ads <30 ms latency; partitioned tables accepting live inserts with auto-created future partitions; full R2 Playwright AR/EN green run.
- **Exit Criteria (RELEASE 2 GATE):** All 19 R2 User Stories green; 20k RPS peak k6 & 4 h soak passed; Hangfire DB isolation verified; zero breaking OpenAPI/AsyncAPI changes; R2 production live and R3 readiness brief completed.
- **Risks:** Partitioning migration locking large R1 tables; strictly use expand-contract migration pattern (`ORB-117`) rehearsed on cloned staging data first.
- **Explicitly NOT in Sprint 13:** Release 3 features (multi-currency SAR/AED/KWD activation, multi-warehouse, courier marketplace, ML recommendations, fraud scoring, ETA e-invoicing API).
