# Decisions and rationale

Why each module is core, supporting or generic; aggregate vs value object; boundaries; ADRs.

## The rules we decide by

Every decision in this document comes from a small set of tests. The two diagrams below are the tests for classifying a subdomain and for modelling a concept. Later sections apply them one by one.

```mermaid
flowchart TD
 A["A subdomain"] --> B{"Does it differentiate us from competitors"}
 B -->|"Yes"| C["Core: full DDD, strongest people, most tests"]
 B -->|"No"| D{"Is it specific to our own business rules"}
 D -->|"Yes"| E["Supporting: Clean Architecture, lighter model"]
 D -->|"No"| F{"Is it solved well by a product or a standard"}
 F -->|"Yes"| G["Generic: buy or integrate, thin vertical slice around it"]
 F -->|"No"| E
```
*Figure 1 · Subdomain classification test. Core gets the most design effort. Generic is bought or integrated.*

**How to read it**

1. Ask first whether a competitor could copy this without hurting us. If not, it is core.
2. Supporting means we must build it because it is ours, but it needs no cleverness.
3. Generic means the world already solved it, so we integrate and keep the surface thin.

```mermaid
flowchart TD
 A["A concept appears in the model"] --> B{"Has an identity that matters over time"}
 B -->|"No"| VO["Value object: immutable, equal by value"]
 B -->|"Yes"| C{"Must it enforce a rule together with other objects in one transaction"}
 C -->|"No, only its own rules"| AR["Its own aggregate root"]
 C -->|"Yes"| D{"Is the cluster small and rarely contended"}
 D -->|"Yes"| E["Entity inside the aggregate, reached only through the root"]
 D -->|"No"| F["Separate aggregates linked by id, consistency through events"]
 AR --> G{"Needs data owned by another module"}
 E --> G
 F --> G
 G -->|"Yes"| H["Keep an id or a small read copy, never an object reference"]
 G -->|"No"| I["Done"]
```
*Figure 2 · Aggregate, entity or value object. The aggregate boundary is a consistency and transaction boundary, not a data-model grouping.*

**How to read it**

1. Identity that matters over time makes it an entity. Otherwise it is a value object.
2. An aggregate exists to protect one invariant in one transaction. Keep it as small as that rule allows.
3. Aggregates refer to each other by id only, and change together only through events.
4. Data owned by another module is never referenced as an object. We keep an id or a small read copy.

## Why each module is core, supporting or generic

| Module | Type | Why | Style and why that style |
|---|---|---|---|
| Ordering | Core | Checkout correctness and the order lifecycle are what buyers and vendors judge us on. Rules change often (partial shipments, returns). | Clean + DDD: a rich state machine and a saga need a domain model that is testable without infrastructure. |
| Inventory | Core | Overselling costs money and trust. Flash-sale contention is a real differentiator. | Clean + DDD: invariants and concurrency tactics must live in a protected model. |
| Payments | Core | Escrow, ledger and commissions are the business model. Mistakes are financial and legal. | Clean + DDD: immutable ledger entries, idempotency and reconciliation need strict modelling. |
| Pricing | Core | Promotions drive conversion and the rule space is combinatorial. | Clean + DDD: Specification pattern for conditions, Strategy pattern for discounts. |
| Catalog | Supporting | Needed and specific to us (attributes, moderation) but mostly CRUD plus a workflow. | Clean, light domain. Most effort goes into the read side (search, filters, caching). |
| Vendors | Supporting | Onboarding and tiers are ours but simple state transitions. | Clean, light domain. |
| Fulfillment | Supporting | Mostly integration with couriers. | Clean with a strong anti-corruption layer for courier APIs. |
| Identity | Supporting around a generic engine | Authentication is generic, so Keycloak does it. Sessions, security events and profiles are ours. | Clean: security logic must be isolated and heavily tested. |
| Reviews | Generic | A common pattern with little unique logic. | Vertical slice: one folder per use case. |
| Notifications | Generic | Templates and delivery. Could be a SaaS later. | Vertical slice behind an interface. |
| Reporting | Generic | Read-only projections, no business decisions. | Vertical slice with hand-written SQL. |

> **Rule of thumb.** Where a mistake costs money, the module is core and gets the full model. Where a mistake is only inconvenient, it gets the lightest structure that keeps the boundary clean.

## Why each concept is an aggregate, an entity or a value object

### 3.1 Aggregates and entities

| Concept | Modelled as | Why | References by id |
|---|---|---|---|
| SubOrder | Aggregate root | Enforces the state machine and totals. One vendor per aggregate means vendors never block each other. | Buyer, Store, SKUs |
| OrderLine | Entity inside SubOrder | Needs identity (cancel one line) but has no meaning outside its order. | SKU |
| OrderGroup | Separate aggregate (saga) | Coordinates several SubOrders. Merging them would create one huge aggregate and a lock across vendors. | SubOrders |
| Cart | Separate aggregate | Different lifecycle (expires, merges), high churn, weaker consistency needs. | User or guest id |
| StockItem | Aggregate root | Protects Available at least zero. One row per SKU per warehouse allows atomic updates. | SKU |
| Reservation | Separate aggregate | Many, short-lived, expire by TTL. Embedding them would bloat the hottest row. | StockItems, OrderGroup |
| PaymentIntent | Aggregate root | Protects refunds not exceeding captures and mirrors provider state. | OrderGroup |
| JournalEntry | Aggregate root, immutable | A balanced entry is the invariant. Balances are derived from entries, never edited. | Ledger accounts |
| Coupon, Promotion | Aggregate roots | Caps, per-user limits and budgets are their own invariants. | Categories, SKUs |
| Product | Aggregate root with Variant entities | Variants do not exist alone and publication rules apply to the whole. | Category, Store |
| Store | Aggregate root with StoreMember entities | Membership rules (exactly one owner) must hold together. | Users |
| Shipment | Aggregate root | Status moves only forward and events are deduplicated. | SubOrder |
| UserSession | Aggregate root | Revocation is irreversible and must be consistent. | User |
| PayoutBatch | Aggregate root with PayoutLine entities | Four-eyes approval and one payment per vendor per batch. | Stores |

### 3.2 Value objects

| Value object | Why not a primitive | Rules inside it |
|---|---|---|
| Money | Prevents adding different currencies and rounding drift | Integer minor units with ISO-4217 currency exponents (`EGP`/`SAR`/`AED`=2, `KWD`/`BHD`/`OMR`=3), explicit rounding |
| Quantity | Prevents negative or fractional units | Whole number, at least 1 where required |
| Sku, OrderId, StoreId (strong ids) | Prevents passing the wrong id to a method | GUIDv7 wrapper, no arithmetic |
| Email, PhoneNumber | Validated once at the edge of the domain | Format, normalization |
| Address | Compared by value, copied into orders as a snapshot | Required parts, country rules, verified courier phone number |
| PriceSnapshot | Frozen price, discounts and tax at checkout | Immutable, sums verified, stores `GrossAmount`, `DiscountAmount`, `NetAmount`, `TaxRate`, `TaxAmount` (14% Egypt VAT-inclusive default per `ADR-0017`), and `CommissionRate` |
| CommissionRate | Snapshotted per order | Between 0 and 100 percent |
| DateRange | Validity windows for prices and promotions | Start before end, no overlap checks by caller |
| IdempotencyKey, TrackingNumber, Rating | Carry format rules | Length, charset, range 1 to 5 |

## Why the boundaries are where they are

```mermaid
flowchart LR
 KC["Keycloak"]:::ext -->|"ACL"| ID["Identity"]
 PP["Payment provider"]:::ext -->|"ACL"| PAY["Payments"]
 CR["Courier"]:::ext -->|"ACL"| FUL["Fulfillment"]
 VEN["Vendors"] -->|"Open host: IVendorsApi"| CAT["Catalog"]
 VEN --> ORD["Ordering"]
 PRC["Pricing"] -->|"Customer supplier: PriceCart"| ORD
 INV["Inventory"] -->|"Customer supplier: Reserve"| ORD
 ORD <-->|"Partnership: saga events"| PAY
 ORD -->|"Events"| FUL
 CAT -->|"Published language events"| INV
 ALL["All modules"] -->|"Conformist"| RPT["Reporting"]
 classDef ext fill:#f48fb1,stroke:#c2185b,color:#111
```
*Figure 3 · Context map. Arrows point from the supplier of a model to the module that uses it.*

**How to read it**

1. ACL (anti-corruption layer): external models are translated at the edge and never enter the domain.
2. Open host service: a stable public API in the module’s Contracts project.
3. Customer and supplier: the consumer states what it needs and the supplier commits to it.
4. Conformist: Reporting accepts whatever the producers publish, so producers are never shaped by report needs.

```mermaid
flowchart TD
 A["Module A needs something from module B"] --> B{"Is the answer needed now to finish this request"}
 B -->|"Yes"| C["Sync: call the public API of B in process"]
 B -->|"No"| D{"Did something happen that others may care about"}
 D -->|"Yes"| E["Async: integration event through outbox and RabbitMQ"]
 D -->|"No"| F{"Is the data read often and read only"}
 F -->|"Yes"| G["Keep a read copy updated by events"]
 F -->|"No"| H["Reconsider the boundary: the modules may belong together"]
 C --> I["Timeout, circuit breaker, never chain deeper than one hop"]
 E --> J["Idempotent consumer, versioned contract"]
```
*Figure 4 · Sync or async between modules. Most interactions fall out of three questions.*

**How to read it**

1. If the caller cannot continue without the answer, call synchronously through the public API.
2. If something happened that others may care about, publish an event.
3. If a boundary needs constant chatter, the data belongs in a read copy or the modules belong together.

| Interaction | Style | Why |
|---|---|---|
| Ordering to Pricing: PriceCart | Sync | The checkout cannot continue without a current price. |
| Ordering to Inventory: Reserve | Sync | The buyer needs an immediate yes or no, and the update is atomic. |
| Ordering to Payments: Authorize | Sync start, async result | Providers are slow (3DS), so the outcome returns as an event. |
| Catalog to Inventory and Pricing on publish | Async | They only need to prepare data. Nobody waits. |
| Any module to Notifications | Async | Best effort, must never block a business flow. |
| Any module to Reporting | Async | Reporting is a conformist consumer. |
| Catalog or Ordering to Vendors: is the store active | Sync with short cache | Tiny, frequent question. An event copy would add lag with no benefit. |
| Store name shown on listings | Read copy | Updated by a VendorProfileChanged event. Avoids a call per listing. |
| Product title on an order line | Snapshot | An order is a historical fact. It must not change when the product does. |

## Architecture and technology decisions (ADRs)

| ADR | Decision | Why | Rejected, and trade-off |
|---|---|---|---|
| 001 | Modular monolith | One deployable, simple operations and transactions, with strict boundaries so modules can be extracted later. | Microservices first: operational cost and distributed complexity before the domain is understood. Trade-off: one release train. |
| 002 | Schema per module, one database role per module | The database enforces the boundary, not only convention. | Shared schema: invites cross-module joins. Trade-off: no cross-module SQL, so reports need projections. |
| 003 | CQRS with EF Core writes and Dapper reads | EF tracks aggregates and concurrency. Dapper gives fast, explicit read SQL. | EF for everything: slow, over-fetching reads. Trade-off: two data access styles to maintain. |
| 004 | In-house messaging on RabbitMQ.Client with outbox and inbox | Full control and no licence risk. Provides retries with backoff, dead-letter queues, publisher confirms and idempotent consumers. | MassTransit or Wolverine: faster start. Trade-off: we own the plumbing and must test it hard. Revisit if the team grows. |
| 005 | In-house dispatcher with pipeline behaviors and notifications | Small, fast and customised. Same pipeline for logging, validation, authorization, idempotency and transactions. | MediatR: licence terms. Trade-off: we maintain about a hundred lines of infrastructure. |
| 006 | Keycloak with a BFF cookie session | Proven identity engine and no tokens in the browser. | Tokens in browser storage: exposed to XSS. Trade-off: the BFF must be scaled and secured. |
| 007 | Immediate logout through a Redis revocation check | Makes stateless JWTs revocable in seconds. | Very short tokens only: too many refreshes. Trade-off: one Redis lookup per request. |
| 008 | Feature-first folders in every layer | All files of a feature sit together, so changes stay local. | Technical folders (Entities, Enums): scatter one feature across the tree. |
| 009 | Result pattern for business failures | Business rejections are normal and typed. Exceptions stay for real faults. | Exceptions for control flow: slow and hidden in signatures. |
| 010 | Double-entry immutable ledger | Auditable, reconcilable money. Corrections are new entries. | Mutable balances: cannot be audited. |
| 011 | Reserve stock first, with a TTL and sharded counters in flash sales | Stock is the scarcer resource and failures are cheap to undo. | Authorize first: refunds for stock-outs. Trade-off: reservations need an expiry job. |
| 012 | Hangfire for background jobs | Dashboard, retries, recurring jobs and PostgreSQL storage. Fits expiry, window-close, payout and reconciliation jobs. | Quartz: less operational tooling. Trade-off: jobs must be idempotent. Revisit if long workflows appear. |
| 013 | GitHub Actions for CI/CD | Close to the code, rich marketplace, reusable workflows. | Other CI servers: no advantage here. |
| 014 | Angular workspace with three portals | Storefront, vendor portal and admin share libraries but deploy and secure separately. | One big app: mixed audiences and bundle size. |
| 015 | PostgreSQL full-text search first with Arabic normalization + `pg_trgm` | Custom immutable Arabic normalizer (`أ/إ/آ→ا`, `ة→ه`, `ى→ي`, diacritics stripped) + `pg_trgm` GIN indexes behind `IProductSearchIndex`. Trigger dedicated search engine (Meilisearch/OpenSearch) only when >500k SKUs or p95 >120 ms. | Search engine now: operational cost without evidence. |
| 016 | Reporting by projections, finance reads the ledger | Fast dashboards without cross-schema joins, exact finance numbers. | Direct cross-module SQL: breaks boundaries. |
| 017 | Egypt/MENA payment capture, ISO-4217 `Money`, 14% VAT & COD R1.5 (`docs/adr/0017-egypt-payment-vat-capture.md`) | Hybrid capture-at-checkout into Escrow for non-partial-capture Egyptian rails, EGP R1 + 3-decimal MENA readiness, VAT-inclusive snapshot, COD deferred to R1.5. | Strict multi-partial capture on all rails: unsupported by Meeza/wallets. |
| 018 | R1 delivery, Hangfire DB isolation & localization scope (`docs/adr/0018-r1-delivery-and-platform-decisions.md`) | Keeps `US-PAY-04` in R2, keeps in-house RabbitMQ (`ADR-004`) & 3 Nx portals (`ADR-014`), Storefront/Vendor AR+EN in R1 & Admin EN-first RTL-ready, isolates Hangfire in `orbit_jobs` DB, sets 72h/14d/30d timers. | Pulling R2 automation or partitioning into R1: overloads solo 20 h/wk review budget. |

> **Next.** Part 6 lists every event: who publishes it, who reacts, and what each reaction does.
