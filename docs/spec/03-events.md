# Event catalogue and reactions

Every integration event, who reacts and what they do. Also the delivery mechanics (outbox, inbox, RabbitMQ).

## How events travel

```mermaid
sequenceDiagram
 autonumber
 participant H as Command handler
 participant D as PostgreSQL
 participant W as Outbox publisher in Worker
 participant Q as RabbitMQ
 participant C as Consumer
 participant X as Retry and dead-letter queues
 H->>D: one transaction with aggregate change and outbox row
 W->>D: poll unsent rows with SKIP LOCKED
 W->>Q: publish with confirm
 Q-->>W: confirmed
 W->>D: mark row sent
 Q-)C: deliver to the consumer queue
 C->>D: insert inbox row with unique message id
 alt already processed
  C-->>Q: ack and skip
 else new message
  C->>D: run handler and commit with the inbox row
  C-->>Q: ack
 end
 opt handler fails
  C-->>X: nack to retry queue with delay
  X-->>C: redeliver, up to 5 attempts
  X->>X: then park in the dead-letter queue
 end
```
*Figure 1 · Outbox to consumer, with retries. An event is never published before the business change is committed, and never processed twice.*

**Steps**

1. The handler saves the aggregate and an outbox row in one transaction, so there is no “saved but not published” gap.
2. The outbox publisher in the Worker polls with `FOR UPDATE SKIP LOCKED`, so several workers can run without duplicates.
3. RabbitMQ confirms receipt, and only then is the row marked sent.
4. Each consumer first inserts the message id into its inbox table. A unique constraint makes a second delivery a no-op.
5. A failing handler goes to a delay queue and is retried up to five times, then parked in the dead-letter queue for replay.

```mermaid
flowchart LR
 OB["Outbox publisher"] --> EX["Topic exchange per module: orbit.ordering, orbit.payments and so on"]
 EX -->|"routing key module.aggregate.event"| Q1["payments.on-ordering"]
 EX --> Q2["inventory.on-ordering"]
 EX --> Q3["notifications.on-ordering"]
 Q1 --> C1["Consumer with inbox"]
 Q1 -.->|"nack"| R1["Retry queue with TTL delay"]
 R1 -.-> Q1
 Q1 -.->|"after 5 attempts"| D1["Dead-letter queue"]
 D1 --> T["Replay tool with audit trail"]
```
*Figure 2 · RabbitMQ topology. One topic exchange per publishing module, one durable quorum queue per consumer.*

**Steps**

1. Consumers subscribe by routing key, so adding a consumer never touches the publisher.
2. Retry uses a TTL queue with exponential delays (1 s, 5 s, 30 s, 2 min, 10 min).
3. The replay tool re-publishes dead letters one by one and records who did it.

### 1.1 Event envelope and rules

| Field | Purpose |
|---|---|
| EventId | Unique id used for deduplication in the inbox |
| Type and Version | Name such as `ordering.order-group-placed` and schema version, so consumers can handle old and new shapes |
| OccurredAt | UTC time of the business fact |
| CorrelationId, CausationId | Follow one buyer action across modules, and know which event caused this one |
| TraceParent | W3C trace context, so one checkout is one trace |
| AggregateId and AggregateVersion | Let consumers detect reordering and ignore stale events |
| Payload | Only what consumers need. No personal data beyond ids unless required |

> **Rules.** Events are past-tense facts and are never edited. Changes are additive, and breaking changes get a new version published side by side. Consumers must be idempotent and tolerate reordering. Contracts are documented in AsyncAPI and checked by contract tests in CI.

## Reaction map

```mermaid
flowchart LR
 e1["ProductPublished"]:::ev --> r1["Inventory: create stock items"]:::inv
 e1 --> r2["Pricing: create price entries"]:::prc
 e1 --> r3["Reporting: counters"]:::rpt
 e2["OrderGroupPlaced"]:::ev --> r4["Inventory: commit reservations"]:::inv
 e2 --> r5["Notifications: confirmations"]:::ntf
 e2 --> r3
 e3["ShipmentCreated"]:::ev --> r6["Payments: capture"]:::pay
 e3 --> r7["Ordering: mark shipped"]:::ord
 e4["ShipmentDelivered"]:::ev --> r8["Ordering: open return window"]:::ord
 e4 --> r9["Reviews: allow review"]:::rev
 e5["ReturnWindowClosed"]:::ev --> r10["Payments: release escrow, commission"]:::pay
 e6["OrderCancelled"]:::ev --> r11["Payments: void or refund"]:::pay
 e6 --> r12["Inventory: release stock"]:::inv
 e6 --> r13["Pricing: revert coupon"]:::prc
 e7["ReturnCompleted"]:::ev --> r14["Payments: refund and reversal"]:::pay
 e7 --> r15["Vendors: quality score"]:::ven
 e8["VendorSuspended"]:::ev --> r16["Catalog: hide listings"]:::cat
 e8 --> r17["Payments: hold payouts"]:::pay
 e8 --> r18["Ordering: flag open orders"]:::ord
 e9["SessionRevoked"]:::ev --> r19["Identity: Redis revocation"]:::idn
 classDef ev fill:#ffb74d,stroke:#c77700,stroke-width:3px,color:#111
 classDef inv fill:#80cbc4,stroke:#00695c,color:#111
 classDef prc fill:#ffe082,stroke:#b58900,color:#111
 classDef rpt fill:#b0bec5,stroke:#546e7a,color:#111
 classDef ntf fill:#f48fb1,stroke:#c2185b,color:#111
 classDef pay fill:#ce93d8,stroke:#8e3fa5,color:#111
 classDef ord fill:#90caf9,stroke:#1e6fb5,color:#111
 classDef rev fill:#c5e1a5,stroke:#558b2f,color:#111
 classDef ven fill:#ffab91,stroke:#d84315,color:#111
 classDef cat fill:#a5d6a7,stroke:#2e7d32,color:#111
 classDef idn fill:#fff59d,stroke:#b59f00,color:#111
```
*Figure 3 · Key events and who reacts. Each colored box is a consumer in another module. Orange boxes are published events.*

**Steps**

1. The publisher never calls the reacting modules. It writes one event.
2. Each consumer decides alone what to do, in its own transaction.
3. Failures are isolated: if Reporting is down, checkout still works and Reporting catches up later.

```mermaid
sequenceDiagram
 autonumber
 actor A as Admin
 participant VN as Vendors
 participant Q as RabbitMQ
 participant C as Catalog
 participant I as Inventory
 participant Y as Payments
 participant O as Ordering
 participant N as Notifications
 A->>VN: SuspendVendor with reason
 VN->>VN: Store Suspended and outbox row
 VN-)Q: VendorSuspended
 par Catalog queue
  Q-)C: VendorSuspended
 and Payments queue
  Q-)Y: VendorSuspended
 and Ordering queue
  Q-)O: VendorSuspended
 and Notifications queue
  Q-)N: VendorSuspended
 end
 C->>C: unpublish all store listings
 C-)Q: ProductUnpublished for each product
 Q-)I: ProductUnpublished
 I->>I: block new reservations
 Y->>Y: hold payouts and escrow releases
 O->>O: stop new orders, flag unshipped orders for review
 N->>N: notify vendor and support
```
*Figure 4 · Cascade example: a vendor is suspended. One decision fans out into a chain of reactions across five modules.*

**Steps**

1. Vendors changes its own state and publishes `VendorSuspended`.
2. Catalog, Payments, Ordering and Notifications each receive it on their own queue.
3. Catalog unpublishes the listings and publishes its own events, which Inventory reacts to. Reactions can trigger further events, forming a chain.
4. No module calls another directly, and each step is retried and traced on its own.

## Identity, Vendors and Catalog events

### 3.1 Identity

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `UserRegistered` | Keycloak webhook, profile created | **Notifications**: send welcome email<br>**Reporting**: count registration |
| `EmailVerified` | Verification link opened | **Notifications**: confirm *(Ordering enforces email verification synchronously via fresh JWT `email_verified` claim or cached `IIdentityApi`, avoiding eventual-consistency checkout blocks)* |
| `MfaEnrolled` | Second factor confirmed | **Notifications**: security email |
| `SessionRevoked` | Logout, revoke, reuse or password change *(Redis `sid`/`not-before` written synchronously before publishing)* | **Notifications**: optional new-device alert<br>**Reporting**: security audit |
| `SecurityIncidentRaised` | Refresh token reuse or abnormal login | **Notifications**: alert user and security team<br>**Reporting**: security board |
| `PasswordChanged` | Reset or change | **Identity**: revoke all other sessions<br>**Notifications**: security email |
| `AccountLocked` | Brute-force threshold reached | **Notifications**: unlock instructions<br>**Reporting**: security board |
| `UserSuspended` | Admin action | **Identity**: revoke all sessions with a not-before time<br>**Ordering**: block new checkouts |
| `UserDeletionRequested` | Buyer asks to delete the account | **Ordering**: anonymize addresses after the grace period<br>**Reviews**: anonymize author<br>**Notifications**: remove preferences |
| `UserAnonymized` | Grace period ends | **Every module**: erase its personal data and confirm |

### 3.2 Vendors

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `VendorApplicationSubmitted` | Vendor submits documents | **Notifications**: alert reviewers<br>**Reporting**: onboarding funnel |
| `VendorApproved` | Admin approves | **Identity**: grant VendorOwner role<br>**Notifications**: email vendor<br>**Catalog**: allow product creation |
| `VendorRejected` | Admin rejects with reason | **Notifications**: email the reason |
| `VendorSuspended` | Admin or policy suspends | **Catalog**: hide all listings<br>**Payments**: hold payouts<br>**Ordering**: stop new orders, flag open ones<br>**Notifications**: notify vendor |
| `VendorReinstated` | Suspension lifted | **Catalog**: restore listings<br>**Payments**: resume payouts |
| `VendorTierChanged` | Monthly tier job | **Payments**: use the new commission for new orders only<br>**Notifications**: tell vendor |
| `VendorProfileChanged` | Store name or policies edited | **Catalog**: refresh the store name copy and invalidate caches |
| `StaffInvited` | Owner invites staff | **Notifications**: invitation email<br>**Identity**: prepare role binding |

### 3.3 Catalog

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `ProductSubmitted` | Vendor submits for moderation | **Notifications**: alert moderators |
| `ProductRejected` | Moderator rejects | **Notifications**: tell vendor with reason |
| `ProductPublished` | Moderator approves | **Inventory**: create zero stock items<br>**Pricing**: create price entries<br>**Reporting**: counters |
| `ProductUnpublished` | Vendor, admin or suspension | **Inventory**: block new reservations<br>**Ordering**: flag item unavailable in carts<br>**Reporting**: counters |
| `ProductChanged` | Content or attributes edited | **Ordering**: refresh title in carts (never in placed orders)<br>**Catalog**: invalidate cache tags |

## Inventory and Pricing events

### 4.1 Inventory

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `StockAdjusted` | Vendor or system adjusts stock | **Catalog**: update availability on the listing<br>**Reporting**: stock movements |
| `StockReserved` | Reservation accepted | **Ordering**: continue the saga and authorize payment |
| `StockReservationFailed` | Not enough stock | **Ordering**: reject the order group and tell the buyer |
| `ReservationCommitted` | Order placed | **Reporting**: reserved to sold |
| `ReservationReleased` | Cancel or payment failure | **Catalog**: refresh availability |
| `ReservationExpired` | TTL passed (Hangfire job) | **Ordering**: cancel the pending order group<br>**Payments**: void any authorization |
| `StockLow` | Below threshold | **Notifications**: alert vendor<br>**Reporting**: low stock list |
| `ItemRestocked` | Returned item in good condition | **Catalog**: refresh availability<br>**Reporting**: returns report |
| `ItemMarkedDamaged` | Returned item damaged | **Vendors**: record quality issue<br>**Payments**: open vendor claim if vendor fault<br>**Reporting**: write-offs |

### 4.2 Pricing

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `PriceChanged` | Price list updated | **Catalog**: update display price<br>**Ordering**: carts show the new price at next revalidation |
| `CouponRedeemed` | Redemption accepted | **Reporting**: campaign spend |
| `CouponRedemptionReverted` | Order cancelled or payment failed | **Reporting**: campaign spend corrected |
| `CouponExhausted` | Cap reached | **Notifications**: alert campaign owner |
| `PromotionExpired` | End date reached | **Catalog**: remove promotion badge<br>**Reporting**: close campaign |

## Ordering events

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `CheckoutStarted` | Buyer confirms | **Reporting**: funnel step |
| `OrderGroupPlaced` | Payment authorized, sub-orders created | **Inventory**: commit reservations<br>**Pricing**: confirm coupon redemption<br>**Payments**: link intent to order<br>**Notifications**: confirmations to buyer and vendors<br>**Reporting**: GMV and funnel |
| `OrderGroupRejected` | No stock or payment failure | **Notifications**: tell buyer<br>**Reporting**: funnel drop-off |
| `OrderConfirmed` | Vendor accepts | **Fulfillment**: materialize `PendingShipment` address/store snapshot<br>**Notifications**: tell buyer |
| `OrderPacked` | Vendor packs | **Notifications**: tell buyer |
| `OrderShipped` | Shipment created | **Notifications**: tracking link<br>**Reporting**: fulfilment time |
| `OrderDelivered` | Courier confirms | **Reviews**: allow a review<br>**Notifications**: ask for feedback<br>**Reporting**: delivery time |
| `OrderCancelled` | Buyer or vendor cancels | **Payments**: void or refund<br>**Inventory**: release stock<br>**Pricing**: revert coupon<br>**Notifications**: notify both<br>**Reporting**: cancellations |
| `LineCancelled` | One line cancelled | **Payments**: partial void or refund<br>**Inventory**: release those units<br>**Vendors**: cancellation score<br>**Notifications**: notify buyer |
| `ReturnRequested` | Buyer asks within the window | **Notifications**: tell vendor |
| `ReturnApproved` | Vendor approves | **Fulfillment**: create return shipment<br>**Notifications**: label to buyer |
| `ReturnRejected` | Vendor rejects | **Notifications**: tell buyer<br>**Reporting**: support queue |
| `ReturnCompleted` | Return received and accepted | **Payments**: refund and ledger reversal<br>**Vendors**: quality score<br>**Reporting**: return rate |
| `ReturnWindowClosed` | Hangfire job after 14 days | **Payments**: release escrow and charge commission |
| `OrderCompleted` | Window closed with no return | **Vendors**: completed count for tier<br>**Reporting**: completed GMV |

## Payments events

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `PaymentAuthorized` | Provider authorizes | **Ordering**: place sub-orders (or trigger auto-void if `OrderGroup` already expired)<br>**Reporting**: authorization rate |
| `LatePaymentAuthorized` | Provider authorizes after reservation/order expiry | **Payments**: auto-void (or refund if pre-captured into escrow)<br>**Reporting**: late-auth voids |
| `PaymentFailed` | Provider declines | **Ordering**: release stock, revert coupon, reject<br>**Notifications**: ask buyer to retry |
| `PaymentCaptured` | Capture on shipment | **Ordering**: mark paid<br>**Reporting**: revenue |
| `PaymentVoided` | Authorization voided | **Notifications**: confirm to buyer<br>**Reporting**: voids |
| `RefundIssued` | Refund completed | **Ordering**: mark refunded<br>**Notifications**: refund confirmation<br>**Reporting**: refund report |
| `EscrowReleased` | Return window closed | **Payments**: charge commission<br>**Notifications**: payout forecast update<br>**Reporting**: escrow report |
| `CommissionCharged` | Commission posted | **Reporting**: take rate |
| `VendorBalanceCredited` | Balance increased | **Reporting**: vendor dashboard |
| `LedgerReversalPosted` | Refund or correction | **Reporting**: finance reports |
| `PayoutBatchBuilt` | Nightly job | **Notifications**: alert Finance for review |
| `PayoutBatchApproved` | Second officer approves | **Payments**: send payouts to the bank |
| `PayoutSent` | Bank accepts | **Notifications**: tell vendor<br>**Reporting**: payouts |
| `PayoutFailed` | Bank rejects | **Payments**: restore vendor balance<br>**Notifications**: alert Finance and vendor |
| `ReconciliationDiscrepancyFound` | Daily job finds a difference | **Notifications**: alert Finance and open a ticket |
| `ChargebackOpened` | Provider notifies | **Payments**: hold vendor payout for the amount<br>**Ordering**: flag the order<br>**Notifications**: alert Support |

## Fulfillment and Reviews events (Notifications and Reporting only consume)

### 7.1 Fulfillment

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `ShipmentCreated` | Vendor books courier | **Payments**: capture payment<br>**Ordering**: mark shipped<br>**Notifications**: tell buyer |
| `ShipmentInTransit` | Courier webhook | **Ordering**: update tracking |
| `ShipmentDelivered` | Courier webhook | **Ordering**: mark delivered and open the return window<br>**Reviews**: allow review |
| `DeliveryFailed` | Courier cannot deliver | **Ordering**: return-to-sender path<br>**Payments**: refund<br>**Inventory**: restock after inspection<br>**Notifications**: tell buyer |
| `ReturnShipmentCreated` | Return approved | **Notifications**: label to buyer |
| `ReturnReceived` | Warehouse scans parcel | **Inventory**: inspect and restock or mark damaged<br>**Ordering**: advance return to inspection/completion *(Payments refunds ONLY on `ReturnCompleted`, never on `ReturnReceived`, preventing double refunds)* |

### 7.2 Reviews

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `ReviewSubmitted` | Verified buyer posts | **Notifications**: alert moderators |
| `ReviewPublished` | Moderator approves | **Catalog**: update rating copy<br>**Vendors**: update score<br>**Reporting**: reviews |
| `ReviewRejected` | Moderator rejects | **Notifications**: tell author |

> **Next.** Part 7 is the full solution tree for every module, the Angular workspace, tests, deployment and tooling.
