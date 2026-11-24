# Event storming

Pivotal events, process boards, aggregates, policies, read models, hotspots.

## Method and legend

```mermaid
flowchart LR
 A(["Actor"]):::actor --> C["Command"]:::cmd --> AG["Aggregate"]:::agg --> E["Domain event"]:::ev --> P["Policy: whenever event then command"]:::pol --> C2["Next command"]:::cmd
 E --> RM["Read model"]:::rm
 X["External system"]:::ext -.-> E
 H["Hotspot or open question"]:::hot
 PV["Pivotal event: marks a boundary"]:::pivot
 classDef actor fill:#fff59d,stroke:#b59f00,color:#111
 classDef cmd fill:#90caf9,stroke:#1e6fb5,color:#111
 classDef agg fill:#ffd54f,stroke:#b58900,color:#111
 classDef ev fill:#ffb74d,stroke:#c77700,color:#111
 classDef pivot fill:#ffb74d,stroke:#c62828,stroke-width:4px,color:#111
 classDef pol fill:#ce93d8,stroke:#8e3fa5,color:#111
 classDef rm fill:#a5d6a7,stroke:#2e7d32,color:#111
 classDef ext fill:#f48fb1,stroke:#c2185b,color:#111
 classDef hot fill:#ef9a9a,stroke:#c62828,color:#111
```
*Figure 1 · Sticky legend. The same colors are used on every board in this part.*

**How the workshop runs**

1. **Chaotic exploration**: everyone writes domain events in past tense, with no order.
2. **Timeline**: events are ordered left to right. Duplicates merge, and gaps become questions.
3. **Pivotal events**: moments after which the language, the owner or the rules change. These become module boundaries.
4. **Commands and actors**: for each event, who or what caused it, and what intent was expressed.
5. **Aggregates**: which object must enforce the rule that decides the command, in one consistency boundary.
6. **Policies and read models**: every “whenever X then Y” reaction, and every screen or report that needs data.
7. **Hotspots**: disagreements are written down, discussed and resolved. Section 6 lists ours.

## Big picture timeline

```mermaid
flowchart LR
 subgraph ID["Identity"]
  direction TB
  i1["UserRegistered"]:::ev --> i2["EmailVerified"]:::ev --> i3["SessionStarted"]:::ev
 end
 subgraph VC["Vendors and Catalog"]
  direction TB
  v1["VendorApproved"]:::ev --> v2["ProductPublished"]:::pivot
 end
 subgraph IP["Inventory and Pricing"]
  direction TB
  s1["StockAdjusted"]:::ev --> s2["PriceSet"]:::ev
 end
 subgraph OR["Ordering"]
  direction TB
  o1["CheckoutStarted"]:::ev --> o2["StockReserved"]:::ev --> o3["OrderGroupPlaced"]:::pivot
 end
 subgraph PY["Payments"]
  direction TB
  p1["PaymentAuthorized"]:::ev --> p2["PaymentCaptured"]:::pivot
 end
 subgraph FU["Fulfillment"]
  direction TB
  f1["OrderPacked"]:::ev --> f2["ShipmentCreated"]:::ev --> f3["ShipmentDelivered"]:::pivot
 end
 subgraph ST["Settlement"]
  direction TB
  t1["ReturnWindowClosed"]:::pivot --> t2["EscrowReleased"]:::ev --> t3["PayoutSent"]:::ev
 end
 ID --> VC --> IP --> OR --> PY --> FU --> ST
 classDef ev fill:#ffb74d,stroke:#c77700,color:#111
 classDef pivot fill:#ffb74d,stroke:#c62828,stroke-width:4px,color:#111
```
*Figure 2 · Domain timeline by module. Thick red borders are pivotal events. Each lane is a candidate bounded context.*

| Pivotal event | What changes after it | Boundary it reveals |
|---|---|---|
| ProductPublished | A draft with rich content becomes something that is priced and stocked | Catalog vs Inventory vs Pricing |
| OrderGroupPlaced | An intention to buy becomes a commitment with frozen prices | Cart vs Order, Pricing vs Ordering |
| PaymentCaptured | Held money becomes escrow, owned by the ledger | Ordering vs Payments |
| ShipmentDelivered | Responsibility moves from vendor to buyer, a timer starts | Ordering vs Fulfillment |
| ReturnWindowClosed | Escrow becomes the vendor’s money | Order lifecycle vs Settlement |

## Process board: checkout

```mermaid
flowchart LR
 b(["Buyer"]):::actor --> c1["StartCheckout"]:::cmd --> a1["OrderGroup"]:::agg --> e1["CheckoutStarted"]:::ev
 e1 --> pl1["Policy: price then reserve"]:::pol --> c2["ReserveStock"]:::cmd --> a2["Reservation"]:::agg --> e2["StockReserved"]:::ev
 a2 --> e2x["StockReservationFailed"]:::ev --> pl2["Policy: reject the order"]:::pol --> c2x["RejectOrderGroup"]:::cmd
 e2 --> pl3["Policy: reserved then authorize"]:::pol --> c3["AuthorizePayment"]:::cmd --> a3["PaymentIntent"]:::agg --> e3["PaymentAuthorized"]:::ev
 xp["Payment provider"]:::ext -.-> a3
 a3 --> e3x["PaymentFailed"]:::ev --> pl4["Policy: release stock, revert coupon"]:::pol --> c4["ReleaseReservation"]:::cmd
 e3 --> pl5["Policy: authorized then place order"]:::pol --> c5["PlaceOrder"]:::cmd --> a4["SubOrder"]:::agg --> e4["OrderGroupPlaced"]:::pivot
 e4 --> rm1["Read model: buyer order list"]:::rm
 e4 --> pl6["Policy: commit reservations, notify"]:::pol
 h1["Hotspot: reserve before or after payment"]:::hot
 classDef actor fill:#fff59d,stroke:#b59f00,color:#111
 classDef cmd fill:#90caf9,stroke:#1e6fb5,color:#111
 classDef agg fill:#ffd54f,stroke:#b58900,color:#111
 classDef ev fill:#ffb74d,stroke:#c77700,color:#111
 classDef pivot fill:#ffb74d,stroke:#c62828,stroke-width:4px,color:#111
 classDef pol fill:#ce93d8,stroke:#8e3fa5,color:#111
 classDef rm fill:#a5d6a7,stroke:#2e7d32,color:#111
 classDef ext fill:#f48fb1,stroke:#c2185b,color:#111
 classDef hot fill:#ef9a9a,stroke:#c62828,color:#111
```
*Figure 3 · Checkout saga board. Two failure branches, each with a compensating policy.*

**Reading the board**

1. The buyer’s intent is the command `StartCheckout`. The `OrderGroup` aggregate (the saga) records progress and emits `CheckoutStarted`.
2. Each policy is a handler in Ordering that reacts to an event and sends the next command. Policies hold no business rules, only sequencing.
3. Failure branches are first-class events. `StockReservationFailed` rejects the order. `PaymentFailed` releases stock and reverts the coupon.
4. The payment provider is an external system behind an anti-corruption layer, so its vocabulary never reaches the domain.
5. The pivotal event `OrderGroupPlaced` feeds read models and starts everything downstream.

## Process board: return, restock and refund

```mermaid
flowchart LR
 b(["Buyer"]):::actor --> c1["RequestReturn"]:::cmd --> a1["SubOrder"]:::agg --> e1["ReturnRequested"]:::ev
 e1 --> pl1["Policy: notify vendor"]:::pol
 v(["Vendor"]):::actor --> c2["ApproveReturn"]:::cmd --> a1b["ReturnRequest"]:::agg --> e2["ReturnApproved"]:::ev
 e2 --> pl2["Policy: create return shipment"]:::pol --> c3["CreateReturnShipment"]:::cmd --> a2["Shipment"]:::agg --> e3["ReturnReceived"]:::ev
 e3 --> c4["InspectItem"]:::cmd --> a3["StockItem"]:::agg --> e4["ItemRestocked"]:::ev
 a3 --> e4x["ItemMarkedDamaged"]:::ev
 e3 --> pl3["Policy: received then refund"]:::pol --> c5["IssueRefund"]:::cmd --> a4["PaymentIntent"]:::agg --> e5["RefundIssued"]:::ev
 e5 --> pl4["Policy: reverse commission"]:::pol --> c6["PostReversal"]:::cmd --> a5["JournalEntry"]:::agg --> e6["LedgerReversalPosted"]:::ev
 e5 --> rm1["Read model: refund report"]:::rm
 e2 -.-> e2r["ReturnRejected when vendor declines"]:::ev
 h1["Hotspot: refund when vendor balance is negative"]:::hot
 classDef actor fill:#fff59d,stroke:#b59f00,color:#111
 classDef cmd fill:#90caf9,stroke:#1e6fb5,color:#111
 classDef agg fill:#ffd54f,stroke:#b58900,color:#111
 classDef ev fill:#ffb74d,stroke:#c77700,color:#111
 classDef pol fill:#ce93d8,stroke:#8e3fa5,color:#111
 classDef rm fill:#a5d6a7,stroke:#2e7d32,color:#111
 classDef hot fill:#ef9a9a,stroke:#c62828,color:#111
```
*Figure 4 · Return board. Restock (Inventory) and refund (Payments) are separate reactions to the same event.*

**Reading the board**

1. The return request is a command on `SubOrder`, because only the SubOrder knows its state and return window.
2. `ReturnReceived` triggers two independent branches: inspection (stock decision) and refund (money decision).
3. Inspection yields `ItemRestocked` or `ItemMarkedDamaged`, and only Inventory owns that outcome.
4. `RefundIssued` triggers the commission reversal, written as new ledger entries and never as edits.

## Process board: settlement and payout

```mermaid
flowchart LR
 t(["Hangfire timer"]):::actor --> c1["CloseReturnWindow"]:::cmd --> a1["SubOrder"]:::agg --> e1["ReturnWindowClosed"]:::pivot
 e1 --> pl1["Policy: release escrow"]:::pol --> c2["ReleaseEscrow"]:::cmd --> a2["LedgerAccount"]:::agg --> e2["EscrowReleased"]:::ev
 e2 --> pl2["Policy: charge commission"]:::pol --> c3["ChargeCommission"]:::cmd --> a3["JournalEntry"]:::agg --> e3["CommissionCharged"]:::ev --> e4["VendorBalanceCredited"]:::ev
 e4 --> rm1["Read model: vendor balance"]:::rm
 f(["Finance officer"]):::actor --> c4["ApprovePayoutBatch"]:::cmd --> a4["PayoutBatch"]:::agg --> e5["PayoutBatchApproved"]:::ev
 e5 --> pl3["Policy: send to bank"]:::pol --> c5["SendPayouts"]:::cmd
 bank["Provider or bank"]:::ext -.-> c5
 c5 --> e6["PayoutSent"]:::ev
 c5 --> e7["PayoutFailed"]:::ev --> pl4["Policy: restore balance and alert"]:::pol
 h1["Hotspot: commission rate changes mid-order"]:::hot
 classDef actor fill:#fff59d,stroke:#b59f00,color:#111
 classDef cmd fill:#90caf9,stroke:#1e6fb5,color:#111
 classDef agg fill:#ffd54f,stroke:#b58900,color:#111
 classDef ev fill:#ffb74d,stroke:#c77700,color:#111
 classDef pivot fill:#ffb74d,stroke:#c62828,stroke-width:4px,color:#111
 classDef pol fill:#ce93d8,stroke:#8e3fa5,color:#111
 classDef rm fill:#a5d6a7,stroke:#2e7d32,color:#111
 classDef ext fill:#f48fb1,stroke:#c2185b,color:#111
 classDef hot fill:#ef9a9a,stroke:#c62828,color:#111
```
*Figure 5 · Settlement board. A timer is an actor too: time passing is a legitimate cause of a command.*

**Reading the board**

1. The window closing is driven by a Hangfire job, modelled as an actor so the cause of the event is explicit and testable.
2. Escrow release, commission and vendor credit are three steps in one ledger flow, each a balanced journal entry.
3. Payout is a different process with a different actor (Finance) and its own aggregate, so approval rules never leak into order logic.
4. A failed payout restores the vendor balance, so money is never lost between systems.

## Design level: aggregates, policies, read models, hotspots

### 6.1 Aggregates

| Aggregate (module) | Commands | Events | Invariants it protects |
|---|---|---|---|
| SubOrder (Ordering) | Place, Confirm, Pack, Cancel, RequestReturn | OrderPlaced, OrderCancelled, ReturnRequested | Legal state transitions, one vendor, total equals lines, price snapshot immutable |
| OrderGroup (Ordering) | StartCheckout, Advance, Compensate | CheckoutStarted, OrderGroupPlaced | Each saga step runs once, compensations are idempotent |
| Cart (Ordering) | AddItem, Merge, Expire | CartItemAdded, CartMerged | Quantity limits, expiry |
| StockItem and Reservation (Inventory) | Reserve, Commit, Release, Adjust, Restock | StockReserved, ReservationExpired, ItemRestocked | Available never below zero, reservation has a TTL |
| PaymentIntent (Payments) | Authorize, Capture, Void, Refund | PaymentAuthorized, PaymentCaptured, RefundIssued | Refund total never exceeds captured total |
| JournalEntry (Payments) | Post, Reverse | EntryPosted, LedgerReversalPosted | Debits equal credits, entries immutable |
| PayoutBatch (Payments) | Build, Approve, Send | PayoutBatchApproved, PayoutSent | Approver differs from reviewer, each vendor paid once per batch |
| Coupon and Promotion (Pricing) | Create, Redeem, Revert | CouponRedeemed | Global cap and per-user limit never exceeded |
| Product (Catalog) | Draft, Submit, Approve, Unpublish | ProductPublished | Mandatory attributes complete before submit |
| Store (Vendors) | Approve, Suspend, InviteStaff | VendorApproved, VendorSuspended | One owner, staff roles scoped to the store |
| Shipment (Fulfillment) | Create, MarkInTransit, MarkDelivered | ShipmentCreated, ShipmentDelivered | Status only moves forward, events deduplicated by id |
| UserSession (Identity) | Start, Rotate, Revoke | SessionRevoked, RefreshTokenReuseDetected | A revoked session never becomes active again |

### 6.2 Policies (whenever X then Y)

| Whenever | Then | Owner |
|---|---|---|
| ProductPublished | Create stock items and price entries, update counters | Inventory, Pricing, Reporting |
| StockReserved | Authorize payment | Ordering |
| PaymentAuthorized | Place sub-orders | Ordering |
| PaymentFailed or ReservationExpired | Release stock, revert coupon, cancel pending order | Ordering |
| OrderCancelled | Void or refund, release stock, revert coupon, notify | Payments, Inventory, Pricing, Notifications |
| ShipmentCreated | Capture the payment | Payments |
| ShipmentDelivered | Open the return window | Ordering |
| ReturnWindowClosed | Release escrow, charge commission | Payments |
| ReturnReceived | Inspect stock (Inventory) and complete return (Ordering) | Inventory, Ordering |
| ReturnCompleted | Issue proportional refund and commission reversal | Payments |
| VendorSuspended | Hide listings, block payouts | Catalog, Payments |
| SessionRevoked | Write revocation entry to Redis synchronously at logout/revocation; publish event for audit/notifications | Identity |
| PayoutFailed | Restore vendor balance, alert Finance | Payments |

### 6.3 Read models

| Read model | Built from | Served by | Freshness |
|---|---|---|---|
| Product listing page | ProductPublished, PriceSet, StockAdjusted | Catalog (Dapper plus Redis) | Seconds |
| Buyer order list | Order events | Ordering | Immediate |
| Vendor pick list | OrderConfirmed | Ordering | Immediate |
| Vendor dashboard | Order, refund and payout events | Reporting | Under 60 s |
| Admin funnel and GMV | Checkout and order events | Reporting | Under 60 s |
| Trial balance, reconciliation | Ledger entries directly | Payments | Exact |
| Session list per user | Session events | Identity | Seconds |

### 6.4 Hotspots and how they were settled

| Question | Decision |
|---|---|
| Reserve before or after authorizing payment? | Reserve first with a short TTL, release on any failure. Stock is the scarcer resource. |
| Who owns the price at checkout? | Pricing. Catalog keeps a display copy only, and Ordering stores a snapshot. |
| Is OrderGroup or SubOrder the aggregate? | Both, with different jobs: OrderGroup is the saga, SubOrder is the lifecycle aggregate. |
| Commission rate changes mid-order | The rate is snapshotted when the order is placed. |
| Coupon cap under concurrency | Atomic conditional update on a counter row, never read-modify-write. |
| Refund when the vendor balance is negative | Allow it, record a receivable against the vendor, and recover from future payouts. |
| Reporting freshness versus cost | Projections with about 60 seconds lag. Finance reads the ledger directly. |

> **Next.** Part 4 turns the boards into user stories with acceptance criteria and diagrams.
