# Orbit Market: product brief (requirements only)

This brief states WHAT is needed and the constraints. It deliberately says nothing about the design. Anything not specified is yours to decide: list it as an ASSUMPTION.

## 1. Business
A multi-vendor marketplace for physical goods. Independent vendors sell to buyers. The platform owns discovery, checkout, payment protection (escrow), dispute handling and vendor payouts. Vendors own catalog, stock and fulfillment (self-shipped or through couriers). Target: 1 million users in the first year. Flash sales (limited stock, thousands of buyers at once) must work. Languages: Arabic (RTL) and English.

## 2. Actors
Guest, Buyer, Vendor owner, Vendor staff (catalog manager, packer, finance viewer), Platform admin, Support agent, Finance officer. External systems: payment provider, courier companies, identity provider.

## 3. How the platform earns revenue
- Commission per sold item: category-based rate, reduced by a vendor performance tier (Bronze, Silver, Gold). Rate fixed when the order is placed.
- Vendor subscription plans (for example Basic and Pro) that reduce commission and add analytics.
- Ads: sponsored listings. Vendors can pay with a fixed placement fee (for example a homepage banner for a period) and with a pay-per-click auction with daily budgets.
- Payment and payout fees.
- Promotions are funded by the vendor who creates them. The platform never subsidizes a discount.

## 4. Promotion types required
Percentage off; fixed amount off; buy 1 get 1 free; second item at 50%; buy X get Y% off; multi-buy price (3 for 1000); quantity tiers; basket threshold (spend 1000 get 100 off); bundles; free shipping above a threshold; coupon codes (percentage or fixed, minimum basket, maximum discount, global cap, per-user limit, expiry); first-order discount; flash sale price with time window and per-user limit. You define how promotions combine (stacking), in what order they apply, and how refunds of discounted items work.

## 5. Functional requirements
Identity and access: register with email or phone and verify; login with lockout and CAPTCHA; MFA (TOTP, passkeys, SMS or email OTP); password reset; list and revoke sessions; immediate logout (a revoked session is rejected everywhere within seconds); roles plus resource-level rules (vendor staff only for their store); social login; admin impersonation with audit; account export and deletion.
Vendors: application with documents and approval or rejection with reason; store profile and policies; staff invitations with scoped roles; performance tiers; suspend and reinstate.
Catalog: hierarchical categories with attribute templates; products with variants, media, localized content; draft, moderation, publish, unpublish; search with filters and facets; bulk CSV import and export.
Inventory: stock per SKU per warehouse; reservations with expiry; never oversell under concurrency; low-stock alerts; flash-sale limits per buyer.
Pricing: price lists with validity windows; all promotion types above; price snapshot at checkout so later changes never alter placed orders.
Cart and checkout: guest and authenticated cart with merge on login; revalidation of price, stock and vendor status; multi-vendor basket split per vendor; idempotent checkout (double click never creates two orders).
Orders: states from placement to completion or return; cancel before packing; vendor cancel with reason; partial shipment and partial cancel; returns (request, approve, receive, refund); immutable order history.
Payments: authorize at checkout, capture at shipment, void on cancel; escrow until delivery plus return window; double-entry ledger for every money movement; refunds full and partial; commission at settlement; vendor payout batches with approval workflow and protected bank-detail changes; verified, deduplicated provider webhooks; chargebacks; daily reconciliation.
Fulfillment: shipment per vendor sub-order, labels, tracking, courier webhooks, delivery confirmation.
Reviews: verified buyers, one per order line, moderation.
Notifications: localized email, SMS, push with preferences, retries and dead-letter handling.
Reporting: vendor dashboard, admin dashboard, finance reports (trial balance, reconciliation, commission statements), exports; reports may be slightly delayed but must show an as-of time.
Ads: campaigns, budgets, placements, auction, click validation and fraud filtering, ad wallet, reports.

## 6. Non-functional requirements
Scale: 1M registered users, 100k concurrent sessions, 5k RPS sustained, 20k RPS burst on read paths. Performance: p95 read under 150 ms, write under 400 ms, checkout under 2 s. Availability 99.95% for checkout and login. RPO 5 min, RTO 30 min, restores tested. Consistency: strong inside a transaction boundary, eventual between modules with at-least-once delivery and idempotent consumers. Security: OWASP ASVS L2, no card data on our systems, PII encrypted at rest, audit of admin and money actions. Observability: every request traced, RED metrics per endpoint, SLOs with alerts, structured logs without PII. Maintainability: boundaries enforced by tests, coverage gates, zero analyzer warnings. Extractability: any module can later become a service. Deployability: zero-downtime, backward-compatible migrations, feature flags. Accessibility WCAG 2.2 AA.

## 7. Technology and architecture constraints (decided by the owner)
- Latest stable versions of all technologies (.NET LTS, Angular, PostgreSQL, Keycloak, RabbitMQ, Redis).
- Modular monolith first. Inside each module use Clean Architecture with each layer organized by FEATURE, not by technical type (for example a Users folder holds all its related files; no Entities or Enums folders). Simple modules may be vertical slice instead.
- CQRS in all modules. EF Core on the write side, Dapper on the read side.
- PostgreSQL with one schema per module. No module may access another module's schema.
- Module communication is mixed: asynchronous through RabbitMQ, synchronous through public APIs; duplicate small read copies between modules where it helps performance. Reporting must be considered in the design.
- Domain-driven design, explicit handling of concurrency and idempotency.
- In-house lightweight dispatcher with pipeline behaviors and notifications (no MediatR). In-house messaging over RabbitMQ.Client with outbox, inbox, retries, dead-letter queues and replay (MassTransit-like features, no MassTransit).
- Result pattern, ProblemDetails, minimal APIs, global exception handling.
- Keycloak for identity with JWT and refresh tokens, a BFF for the browser, refresh rotation with reuse detection, sessions, immediate logout, CSRF and XSS protections.
- Hangfire for background jobs. GitHub Actions for CI/CD.
- Central package management, enforced code conventions and analyzers, clean code rules.
- Logging, monitoring and observability (OpenTelemetry). Testing: unit, integration, architecture and load tests.
- Angular workspace with three portals: storefront, vendor portal, admin portal.
