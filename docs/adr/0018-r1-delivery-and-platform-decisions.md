# ADR-0018: Release 1 Delivery, Platform & Operational Decisions

- **Status:** Accepted
- **Date:** 2026-11-24
- **Spec references:** `docs/spec/00-overview.md`, `docs/spec/01-architecture-rules.md`, `docs/spec/07-decisions.md`, `docs/plans/reconciled-plan.md` (§3)

## Context

Comparing the Gemini and Claude delivery plans surfaced 8 open platform/scope forks that would cause costly AI rework if left undecided for a solo senior developer (20 h/week, 32 net h/sprint) + AI coding agents launching in Egypt/MENA. Payment/VAT/COD forks are frozen in `ADR-0017`; the remaining platform and scope forks are frozen here.

## Decisions

| # | Area | Frozen Decision | Rationale |
|---|---|---|--- |
| 1 | **Four-Eyes Payout Automation (`US-PAY-04`)** | Keep automated nightly `PayoutBatch` + four-eyes bank dispatch in **Release 2** (Sprint 10/13). Release 1 ships `US-IAM-05` (vendor bank details + step-up MFA + cooling-off), `US-PAY-03` (daily reconciliation), `US-RPT-02` (trial balance), and manual weekly payout CSV export directly from the ledger. | Matches `00-overview.md` and `04-user-stories.md`; saves 1 full sprint before R1 launch while maintaining exact ledger auditability. |
| 2 | **Messaging Implementation (`ADR-004`)** | **Keep in-house `RabbitMQ.Client` with transactional outbox/inbox, 5-stage exponential retry queues, and DLQ** (`ORB-006`, `ORB-007`). | Avoids framework conflicts with our in-house dispatcher (`ADR-005`), preserves zero commercial-license risk, keeps `AGENTS.md` and `Orbit.ArchitectureTests` consistent, and stays tightly bounded (~500 LOC across 2 tasks). |
| 3 | **Three Angular Portals (`ADR-014`)** | **Keep 3 Nx apps** (`storefront`, `vendor-portal`, `admin-portal`) sharing 85%+ code in `libs/shared/*` (`ui`, `auth`, `i18n`, `data-access`). | Thin app shells cost minimal extra code in Nx while giving strict security/network/CSP isolation for `admin-portal` and SSR/CDN optimization for `storefront`. |
| 4 | **Localization Scope (Arabic RTL + English)** | `storefront` and `vendor-portal` ship **full Arabic (`ar-EG`, RTL) + English** in Release 1. `admin-portal` ships **English-first in R1 with RTL CSS logical tokens ready**, completing Arabic Admin localization in Release 2 (`ORB-107`). | Egyptian buyers and vendors get native Arabic RTL on Day 1 while saving ~1 week of internal back-office copy translation in R1. |
| 5 | **Hangfire Storage Isolation** | Isolate Hangfire PostgreSQL storage in a **dedicated database (`orbit_jobs`)** rather than sharing the primary OLTP operational database. | Zero extra cost in local Aspire/beta (separate DB on same instance); prevents Hangfire polling/VACUUM churn from contending with Checkout and Ledger writes at MENA scale. |
| 6 | **Configurable Business Timers** | Configured via module `IOptions` (never hardcoded):<br>• Bank-detail change cooling-off: **72 hours** (`US-IAM-05`)<br>• Order return window: **14 days** (aligns with Egypt Consumer Protection Law)<br>• Account deletion grace period: **30 days** (`03-events.md` §3.1, Egypt PDPL Law 151/2020)<br>• Stock reservation TTL: **10 minutes** (`US-INV-02`) | Removes ambiguity for handlers and tests using `TimeProvider`. |
| 7 | **R1 Scale & Media Simplifications** | • Monthly table partitioning deferred to R2 (`ORB-117`) — standard `(CreatedAt, Id)` indexes in R1.<br>• Sharded flash-sale stock buckets ship with R2 flash sales (`ORB-084`).<br>• Catalog image uploads use strict MIME/size checks + server-side image re-encoding (strips EXIF/payloads) behind `IMediaScanner` in R1; managed cloud AV plugs in during R2.<br>• R1 notifications ship **Email (AR/EN) + in-app inbox**; Egypt SMS/WhatsApp plugs behind `ISmsSender` in R2.<br>• R1 k6 gate verifies **1–2k RPS baseline** (<150 ms p95 reads, <2 s checkout); **20k RPS MENA burst** + Cairo CDN edge caching verified in R2 (`ORB-119`). | Eliminates R1 over-engineering without sacrificing module boundaries or future extractability. |
| 8 | **MENA Cloud Hosting Posture** | Deploy `Api`, `Worker`, and `Bff` as 3 managed containers in a **MENA-proximate cloud region** (UAE/Bahrain/Qatar) behind **Cloudflare/Front Door CDN with a Cairo PoP**, managed PostgreSQL HA + PITR, managed Redis HA, and clustered RabbitMQ. Local dev/CI runs on Aspire + Testcontainers (\$0 cloud dev cost). | Achieves <150 ms p95 reads in Egypt and 99.95% / RPO 5 m / RTO 30 m at startup container cost (\$50–\$150/mo beta). |

## Consequences

- All 8 open decisions from `docs/plans/reconciled-plan.md` §3 are now frozen.
- Matching clarifications are reflected in `docs/spec/` per `AGENTS.md` Rule #7 (`ORB-021`).
