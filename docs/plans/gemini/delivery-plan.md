# Orbit Market — Delivery Plan

**Team & Capacity:** 1 senior .NET/Angular developer (**20 h/week** = 40 h per 2-week sprint; **20% buffer** = **32 net h/sprint**: ~4 h ceremonies/planning + ~28 h architecture, steering & PR review) + AI coding agents.
**Target Market:** Launch in **Egypt** (EGP, Arabic RTL + English, MENA-proximate cloud + Cairo CDN PoP), scaling to **millions of users across Egypt and MENA**.

---

## 1. Releases & Phases

| Release | Sprints | Duration | Goal | Modules Delivered |
|---|---|---|---|---|
| **Phase 0: Foundation & Risk Burn-Down** | Sprint 0 – Sprint 1 | 4 weeks | Walking skeleton (.NET 10 modular host, per-schema Postgres, in-house RabbitMQ outbox/inbox, Nx Angular RTL/LTR, CI + arch tests) + hardened Auth (Keycloak + YARP BFF + Redis immediate logout + step-up MFA). | BuildingBlocks, BFF, Worker, Identity |
| **Phase 1: Supply & Discovery** | Sprint 2 – Sprint 3 | 4 weeks | Vendors apply & get approved; bilingual products moderated & published; Arabic/English faceted search (<150 ms p95); Inventory atomic concurrency (`US-INV-01`) + 10-min TTL expiry (`US-INV-02`); Pricing R1 base prices & snapshots. | Vendors, Catalog, Inventory, Pricing (R1 basics) |
| **Phase 2: Commerce, Money & Fulfillment** | Sprint 4 – Sprint 5 | 4 weeks | Guest/buyer cart merge; idempotent multi-vendor Checkout saga; Payments ACL + immutable double-entry ledger + deduplicated webhooks; vendor pick list, cancellation, basic courier fulfillment, 14-day return window & escrow release with single-rate commission. | Ordering, Payments (R1 core), Fulfillment (R1 basic) |
| **Phase 3: Operate & R1 Launch Gate** | Sprint 6 – Sprint 7 | 4 weeks | Bank-detail step-up MFA + cooling-off, daily reconciliation, trial balance, bilingual email notifications, near-real-time dashboards (<60 s), PDPL erasure foundation, k6 baseline load test, OWASP ASVS L2 security suite, Playwright AR/EN E2E, MENA production deploy + PITR restore drill. | Notifications, Reporting, Ops/QA — **RELEASE 1 LIVE** |
| **Phase 4: Growth & Post-Purchase (R2)** | Sprint 8 – Sprint 11 | 8 weeks | Vendor-funded Promotions engine & capped coupons (`US-PRC-01..06`); flash-sale sharded stock buckets (`US-INV-03`); partial line cancel & returns/inspection/proportional refunds (`US-ORD-04..05`); category commissions, Vendor Tiers (grace month) & Pro Plan (`US-VEN-03..05`); four-eyes automated Payout Batches (`US-PAY-04`); Reviews (`US-REV-01`); Support impersonation (`US-ADM-01`). | Pricing (full), Inventory (flash), Ordering (returns), Vendors (tiers/plans), Payments (payouts/commissions/disputes), Reviews, Identity (impersonation) |
| **Phase 5: Monetization & Peak Scale (R2 Gate)** | Sprint 12 – Sprint 13 | 4 weeks | Core **Ads** module (prepaid AdWallet, fixed banner placements, PPC second-price auction, click-fraud dedup, atomic daily budgets, batched ledger settlement); PostgreSQL monthly partitioning; 20k RPS MENA peak load verification; R2 release cutover. | Ads, Catalog (sponsored), Reporting/Notifications (R2), Ops/Scale — **RELEASE 2 LIVE** |
| **Release 3 (Future — Out of Current Backlog)** | Post-Sprint 13 | TBD | Multi-currency MENA expansion (SAR/AED/KWD 3-decimal support), COD (if not pulled into R1.5), multi-warehouse, courier marketplace, recommendations, fraud scoring, ETA e-invoicing integration. | Cross-platform |

---

## 2. Module & Phase Dependency Graph

```mermaid
flowchart LR
  S0["Sprint 0: Foundation, Outbox/Inbox, CI, Nx"] --> S1["Sprint 1: Keycloak, YARP BFF, Identity, Redis"]
  S1 --> S2["Sprint 2: Vendors & Catalog Authoring"]
  S2 --> S3["Sprint 3: Arabic Search, Inventory Concurrency, Pricing R1"]
  S1 --> S4["Sprint 4: Cart, Checkout Saga, Payments Ledger & ACL"]
  S3 --> S4
  S4 --> S5["Sprint 5: Pick List, Cancel, Fulfillment & Escrow Release"]
  S5 --> S6["Sprint 6: Reconciliation, Step-Up Bank, Notifications, Reporting"]
  S6 --> S7["Sprint 7: R1 Hardening, k6, Security, E2E, MENA Prod"]
  S7 ==> R1(["RELEASE 1 GATE"])
  R1 --> S8["Sprint 8: Promotions Engine & Capped Coupons"]
  R1 --> S9["Sprint 9: Flash Sales, Partial Cancel, Returns & Disputes"]
  S8 --> S9
  S9 --> S10["Sprint 10: Category Commissions, Tiers, Pro Plan, 4-Eyes Payouts"]
  R1 --> S11["Sprint 11: Reviews, Support Impersonation, R2 Exports"]
  S10 --> S12["Sprint 12: Ads Wallet, Placements & PPC Auction"]
  S11 --> S12
  S12 --> S13["Sprint 13: Partitioning, 20k RPS Load Test, R2 Cutover"]
  S13 ==> R2(["RELEASE 2 GATE"])
```

---

## 3. Critical Path

The longest zero-slack dependency chain from Day 1 to Release 1 and Release 2:

1. **Sprint 0 (`ORB-001` → `ORB-003` → `ORB-005` → `ORB-006` → `ORB-007`)**: Egypt payment/VAT spike + `BuildingBlocks.Domain` + PostgreSQL per-schema persistence + in-house RabbitMQ outbox/inbox. Any slip here delays every module.
2. **Sprint 1 (`ORB-011` → `ORB-012` → `ORB-015` → `ORB-016`)**: Keycloak + YARP BFF cookie sessions + Redis immediate logout + step-up MFA. Unblocks all authenticated portals and bank/payout security.
3. **Sprint 2 (`ORB-021` → `ORB-024` → `ORB-025`)**: Vendor approval → Product moderation & `ProductPublished`.
4. **Sprint 3 (`ORB-032` → `ORB-033` → `ORB-035` → `ORB-036`)**: Inventory atomic `ReserveStock` + Pricing `PriceCart`.
5. **Sprint 4 (`ORB-042` → `ORB-043` → `ORB-044` → `ORB-045`)**: Payments immutable ledger + Paymob ACL/webhooks → Ordering Checkout Saga (`StartCheckout` + compensations). **Highest technical risk in R1.**
6. **Sprint 5 (`ORB-050` → `ORB-051` → `ORB-052` → `ORB-053`)**: Fulfillment shipment/delivery webhooks → Capture → 14-day return window close → Escrow release & commission.
7. **Sprint 7 (`ORB-066` → `ORB-067` → `ORB-069`)**: Security/load sign-off → MENA production deploy & PITR restore drill (**Release 1 Gate**).
8. **Sprint 8–10 (`ORB-071` → `ORB-072` → `ORB-080` → `ORB-086` → `ORB-088`)**: Pro-rata promotion allocation → proportional return refunds → dynamic commissions → four-eyes payouts.
9. **Sprint 12–13 (`ORB-097` → `ORB-100` → `ORB-101` → `ORB-106`)**: Ads wallet/auction/click concurrency → Catalog sponsored serving → 20k RPS peak verification (**Release 2 Gate**).

---

## 4. Milestones

| Milestone | Target Sprint | Date Offset | Observable Proof of Completion |
|---|---|---|---|
| **M0: Walking Skeleton** | End of Sprint 0 | Week 2 | Empty host builds with `-warnaserror`; RabbitMQ outbox→inbox round-trip passes on Testcontainers; arch tests & CI green; 3 Nx apps render AR/EN shells. |
| **M1: Secure Identity Live** | End of Sprint 1 | Week 4 | Guest registers/verifies via Keycloak+BFF; TOTP/passkey enrolled; revoked session rejected in <5 s via Redis; reuse detection raises incident. |
| **M2: Catalog & Stock Ready** | End of Sprint 3 | Week 8 | Vendor approved → bilingual product published → Arabic search <150 ms p95; 100 parallel stock reservations on 1 unit yield exactly 1 success. |
| **M3: Money Moves End-to-End** | End of Sprint 5 | Week 12 | Multi-vendor checkout → sandbox payment webhook → vendor pick/pack/ship → courier delivered webhook → 14-day timer closes → balanced escrow release & commission ledger entries. |
| **M4: Release 1 Production Launch** | End of Sprint 7 | Week 16 | All R1 stories green in Playwright AR/EN E2E; OWASP ASVS L2 checks pass; k6 baseline green; MENA prod live with tested PITR restore (RPO ≤5 m, RTO ≤30 m). |
| **M5: Promotions, Returns & Payouts** | End of Sprint 10 | Week 22 | 2,000 parallel coupon redemptions cap at 1,000; partial return refunds exact discounted net & reverses commission; four-eyes payout approved with step-up MFA. |
| **M6: Release 2 Production Launch** | End of Sprint 13 | Week 28 | Ads second-price auction & fixed banners live (50 parallel clicks on 1-click budget charge once); partitions active; 20k RPS burst load test passed. |

---

## 5. Risks & Mitigations

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| **Solo senior dev PR review bottleneck** (agents generate code faster than 28 h/sprint review capacity) | High | High | Strict <300 LOC task cap, WIP limit of 2 active agent PRs, automated CI/arch/format gates filter defects before human review, model routing sends critical code to `STRONG`. |
| **Egypt payment rail mismatch** (Meeza/wallets/local acquirers rejecting multi-partial capture on one `OrderGroup`) | High | High | Mandatory Sprint 0 Spike (`ORB-001`) before writing payment code; design `PaymentIntent` ACL to support capture-at-checkout into escrow fallback cleanly. |
| **Late requirement to add Cash on Delivery (COD) for Egypt** | High | High | Flagged upfront as `OPEN QUESTION` (`ASM-02`). Keep `PaymentMethod` extensible in `Ordering`/`Payments` so COD can slot in as an R1.5 fast-follow without re-architecting the saga. |
| **In-house RabbitMQ outbox/inbox subtle bugs** (poison messages, duplicate delivery, channel leaks) | Medium | High | Front-load in Sprint 0 with dedicated chaos/duplicate/DLQ Testcontainers suite (`ORB-007`) before any module depends on it. |
| **Arabic search relevance poor in PostgreSQL FTS** | Medium | Medium | Custom Arabic normalizer + `pg_trgm` in Sprint 3 (`ORB-030`) with golden Arabic/Egyptian test queries; isolate behind `IProductSearchIndex` for painless swap to Meilisearch/OpenSearch. |
| **Keycloak 26 + YARP BFF step-up / back-channel logout friction** | Medium | High | Build and test with real Keycloak Testcontainer in Sprint 1 (`ORB-018`)—never mock OIDC/PKCE/step-up flows. |
| **Per-click ledger contention in R2 Ads** | Medium | High | Aggregate Ads click charges in `ads` schema and settle to `Payments` ledger in hourly batches (`AR-07`), validated by Sprint 12–13 load tests. |

---

## 6. Key Planning Assumptions

- **ASSUMPTION (Capacity):** Senior dev commits 20 h/week consistently; 20% buffer (8 h/sprint) absorbs unplanned debugging, spikes, and environment drift. Velocity target: **20–28 points/sprint** (~8–10 single-session tasks).
- **ASSUMPTION (Egypt Launch):** R1 launches in **Egypt** in **EGP** (VAT-inclusive 14% display, `OPEN QUESTION` on ETA e-invoicing timing), Arabic RTL + English on Storefront and Vendor Portal, English-first Admin Portal.
- **ASSUMPTION (Infrastructure):** Managed cloud services in a MENA-proximate region + Cairo CDN PoP are approved; Hangfire runs on an isolated PostgreSQL database (per `D-03` or dedicated schema with isolated pool if single DB required).
- **ASSUMPTION (External Sandboxes):** Paymob (or chosen Egyptian PSP) and regional courier (Bosta/Aramex) sandbox credentials are available by Sprint 4; until then, deterministic ACL stubs run in CI.
