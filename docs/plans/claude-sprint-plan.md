# Sprint plan (Claude's version, for comparison)

Assumptions: one senior developer plus AI agents, 2-week sprints, Release 1 first (thinnest journey that earns money safely), then Release 2. Sizes are T-shirt (S, M, L). Every sprint ends with a demo and green CI. Tell me your weekly hours to rescale.

## Principles
- Vertical slices: each sprint delivers something runnable end to end, with the matching thin Angular slice.
- Risky things early: messaging, authentication, concurrency, money.
- Architecture tests and CI from sprint 0, so agents cannot silently break boundaries.
- One module at a time, one user story at a time. 20% buffer in every sprint.

## Release 1
| Sprint | Goal | Backend | Frontend | Exit criteria |
|---|---|---|---|---|
| 0 | Setup | Repo, skeleton, central packages, analyzers, architecture tests, GitHub Actions CI, AGENTS.md and skills, Aspire | Nx workspace, three empty portals | CI green, a deliberate boundary violation fails the build |
| 1 | Building blocks I | Result and Error, base types, dispatcher with behaviors, EF base, Dapper factory | Shared ui, i18n and RTL skeleton | Pipeline order and failure tests pass |
| 2 | Building blocks II | Outbox, inbox, RabbitMQ messaging with retries and DLQ, idempotency store, Hangfire, Api and Worker hosts | - | Event round trip and duplicate message tests with Testcontainers |
| 3 | Observability and edge | OpenTelemetry, Serilog, health, ProblemDetails, rate limits, security headers, BFF skeleton, Keycloak realm | Auth library (bff-auth, csrf, step-up interceptors) | A request is traced from BFF to Api |
| 4 | Identity | Profiles, sessions, Redis revocation, back-channel logout, MFA events, step-up policy | Login, register, sessions page | Reuse detection, immediate logout and step-up tests pass |
| 5 | Vendors | Applications, approval, stores, staff | Vendor application, admin approval | US-VEN-01, US-VEN-02 |
| 6 | Catalog | Categories, product draft to publish, moderation, listing and search queries, cache | Vendor product forms, storefront listing | US-CAT-01, US-CAT-02, listing p95 under 150 ms |
| 7 | Inventory | Stock items, atomic reservation, reservations, expiry job | Vendor stock screen | Concurrency test: 100 buyers, 1 unit, exactly 1 success |
| 8 | Pricing core and cart | Price lists, price snapshot, guest cart and merge | Cart | US-CRT-01 |
| 9 | Ordering and Payments I | Checkout saga start, SubOrder, payment intents (provider sandbox), authorize and void, webhooks with inbox, ledger basics | Checkout | US-ORD-01, failure paths (no stock, declined, expired) |
| 10 | Ordering and Payments II | Confirm, pack, ship, capture, cancel flow, escrow release, commission, refunds basics | Orders list, vendor pick list | US-ORD-02, US-ORD-03, US-PAY-01, ledger always balances |
| 11 | Fulfillment and Notifications | Shipments, courier ACL and webhooks, notification pipeline | Tracking | Courier webhook dedupe test |
| 12 | Reporting and Finance | Projections, vendor and admin dashboards, trial balance, reconciliation job, payout batch with four-eyes | Dashboards | US-RPT-01, US-RPT-02, US-PAY-03, US-PAY-04 |
| 13 | Release 1 hardening | Load tests, security scan and ZAP baseline, chaos tests, runbooks, backup restore drill | UX polish, accessibility | NFR targets met on a test environment, go or no-go |

## Release 2
| Sprint | Goal |
|---|---|
| 14 | Promotions engine I: discount strategies, stacking, allocation, coupons, caps (US-PRC-01 to 05) |
| 15 | Promotions II, commission schedule and resolver, tiers job, Pro plan (US-PRC-06, US-VEN-03 to 05) |
| 16 | Returns and disputes: return flow, restock decision, refund after escrow release, chargebacks, rejected returns |
| 17 | Reviews and vendor quality scores |
| 18 | Ads I: ad wallet, top-up, fixed placements (US-ADS-01) |
| 19 | Ads II: auction, clicks, budget, fraud filter, ad reports (US-ADS-02 to 04) |
| 20 | Release 2 hardening, documentation, load re-test |

## Working agreements
- Definition of Ready: story with criteria, modules and events named, security impact noted, fits in one sprint.
- Definition of Done: criteria automated and green, architecture tests pass, logs and metrics added, docs updated.
- WIP: one story in progress, one agent session per task. PRs under about 300 lines.
- Retrospective every sprint: what did the agents get wrong, and which rule or test would prevent it next time.
