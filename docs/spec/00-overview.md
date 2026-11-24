# Orbit Market: overview

Multi-vendor marketplace for physical goods with escrow payments, vendor-funded promotions and ads. Modular monolith (.NET, Angular). Read this first, then 01-architecture-rules.md, then only the module file you need.

## Business in short
- Buyers browse, buy from several vendors in one checkout, pay (authorize, then capture at shipment), can cancel or return within a window.
- Vendors apply, get approved, list products, ship, and are paid after the return window (escrow released, commission charged, payout batch approved by two people).
- The platform earns commission (category base rate minus tier and plan reductions, charged on net goods), ads (fixed placement fee and pay-per-click auction), vendor subscriptions (Pro plan), and fees (ASSUMPTION, configurable: payment processing fee and payout transfer fee, itemized on the vendor statement).
- Promotions are funded by the vendor who creates them. The platform never subsidizes discounts.

## Actors
| Actor | Role |
|---|---|
| Guest | Browses, has a guest cart |
| Buyer | Registers, verifies email, buys, cancels, returns, reviews |
| Vendor owner and staff | Store, catalog, stock, prices, orders, promotions, ads, payouts |
| Admin | Approves vendors and products, runs moderation and opt-in platform campaigns (vendors choose to join and fund their own discounts) |
| Support | Handles buyers, refunds within a limit, impersonation with audit |
| Finance | Reconciliation, payout review and approval |
| Courier (external) | Delivery and tracking webhooks |
| Payment provider (external) | Authorize, capture, refund, webhooks |

## Releases
- R1 (must, Egypt launch in EGP — see `docs/adr/0017-egypt-payment-vat-capture.md` and `docs/adr/0018-r1-delivery-and-platform-decisions.md`): identity, vendors, catalog (Arabic/English + Arabic FTS normalization), inventory (atomic stock + 10 min TTL), pricing basics (EGP VAT-inclusive 14% price lists, flat/zone vendor shipping, frozen `PriceSnapshot`), cart and multi-vendor checkout (`202` async 3DS), payments with escrow, single-rate commission, vendor bank details + 72 h cooling-off (`US-IAM-05`), daily reconciliation (`US-PAY-03`), trial balance (`US-RPT-02`), and manual weekly payout CSV export, basic fulfillment (1 regional courier ACL + manual fallback), email notifications (AR/EN), core dashboards, Cairo CDN edge caching. Storefront and Vendor Portal ship full Arabic (RTL) + English in R1; Admin Portal ships English-first with RTL tokens ready (Arabic Admin in R2).
- R1.5 (Egypt fast-follow): Cash on Delivery (COD) and local BNPL/wallet extensions (extensible `PaymentMethod` prepared in R1).
- R2: promotions engine, category commission rates, tiers and plans, flash sales (sharded stock buckets), returns and disputes, reviews, automated four-eyes payout batches (`US-PAY-04`), support impersonation, ads (batched ledger settlement), monthly table partitioning, 20k RPS MENA peak verification, ETA e-invoicing API (pending legal sign-off).
- R3: recommendations, multi-currency MENA (SAR/AED/KWD/BHD/OMR using ISO-4217 multi-decimal `Money` ready from R1), multi-warehouse, courier marketplace, fraud scoring.

## Modules
Core: Ordering, Inventory, Payments, Pricing, Ads. Supporting: Catalog, Vendors, Fulfillment, Identity. Generic: Reviews, Notifications, Reporting. Details in 07-decisions.md.

## Non-functional requirements
| Area | Target |
|---|---|
| Scale | 1M registered users, 100k concurrent sessions, 5k RPS sustained, 20k RPS burst on reads |
| Latency | p95 read under 150 ms, write under 400 ms, checkout under 2 s |
| Availability | 99.95% for checkout and login |
| Durability | RPO 5 min, RTO 30 min, tested restores |
| Consistency | Strong inside an aggregate, eventual between modules, at-least-once with idempotent consumers |
| Security | OWASP ASVS L2, PCI scope SAQ-A (no card data on our systems) |
| Observability | Every request traced, RED metrics, SLO alerts, structured logs without PII |
| Quality | Domain coverage 90%+, application 80%+, zero analyzer warnings, architecture tests |
| UX | Responsive, WCAG 2.2 AA, Arabic (RTL) and English |
| Extractability | Any module can become a service without changing its domain |

## Glossary
Sub-Order (part of an order for one vendor, the lifecycle aggregate); Order Group (one checkout, the saga); Reservation (time-boxed stock hold, 10 min); Authorization and Capture (hold money, then take it); Escrow (captured money not yet owed to the vendor); Ledger and Journal Entry (double-entry, immutable); Payout batch (vendor transfers, four-eyes approval); Price snapshot (frozen price, discounts, commission rate); Outbox and Inbox (reliable event publishing and idempotent consumption); Step-up (extra authentication for sensitive actions).

## Reading order
Always: 00-overview.md, 01-architecture-rules.md. Then the module file in modules/. Then only what the task needs: 04-user-stories.md (stories), 03-events.md (events and reactions), 02-order-flows.md and 02a-actor-lifecycles.md (flows), 03b-event-storming.md (aggregates, invariants, policies), 06-pricing-promotions-ads.md (pricing, commission, ads), 05-solution-tree.md (files), 07-decisions.md (why), 08-frontend-rules.md (Angular).
