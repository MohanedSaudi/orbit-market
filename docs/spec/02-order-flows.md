# Order flows and every variant

Checkout saga, failures, fulfillment, settlement, cancel, return, refund, restock, payouts.

## Sub-order state machine

```mermaid
stateDiagram-v2
 [*] --> Pending
 Pending --> Confirmed: payment authorized
 Pending --> Cancelled: payment failed or reservation expired
 Confirmed --> Packed: vendor packs
 Confirmed --> Cancelled: buyer or vendor cancels
 Packed --> Shipped: shipment created, payment captured
 Packed --> Cancelled: cancelled before handover
 Shipped --> Delivered: courier confirms
 Shipped --> ReturnedToSender: delivery failed
 Delivered --> Completed: return window closes
 Delivered --> ReturnRequested: buyer requests return
 ReturnRequested --> Delivered: return rejected
 ReturnRequested --> Returned: item received and refunded
 ReturnedToSender --> Refunded
 Cancelled --> [*]
 Completed --> [*]
 Returned --> [*]
 Refunded --> [*]
```
*Figure 1 · SubOrder states. The state machine lives inside the SubOrder aggregate, so illegal transitions are impossible by construction.*

**Reading the machine**

1. One checkout creates one `OrderGroup` (the saga) and one `SubOrder` per vendor. Each SubOrder has its own state.
2. Cancellation is allowed until handover (Pending, Confirmed, Packed). After Shipped the only exits are delivery, return to sender, or a return.
3. Payment is authorized at Pending to Confirmed and captured at Packed to Shipped, so most cancellations need only a void, not a refund.
4. Completed is reached only when the return window closes. That event releases escrow to the vendor.

## Checkout, happy path

```mermaid
sequenceDiagram
 autonumber
 actor B as Buyer
 participant S as SPA and BFF
 participant O as Ordering
 participant P as Pricing
 participant I as Inventory
 participant Y as Payments
 participant X as Payment provider
 participant Q as RabbitMQ
 participant N as Notifications
 B->>S: confirm checkout with Idempotency-Key
 S->>O: StartCheckout
 O->>O: idempotency check, OrderGroup Started
 O->>P: PriceCart via public API
 P-->>O: price snapshot, coupon applied
 O->>I: Reserve stock with 10 minute TTL
 I-->>O: reservation ids
 O->>Y: InitiatePayment (auth or capture-to-escrow per ADR-0017)
 Y->>X: initiate with provider idempotency key
 X-->>Y: 3DS redirect / payment token
 Y-->>O: payment initiated (Pending)
 O-->>S: 202 Accepted with order group + 3DS token
 Note over B,X: buyer completes 3DS asynchronously
 X-)Y: signed webhook (authorized or captured into Escrow)
 Y-)Q: PaymentAuthorized (or PaymentCaptured)
 Q-)O: PaymentAuthorized
 O->>O: create SubOrders per vendor, write outbox
 O-)Q: OrderGroupPlaced
 Q-)I: commit reservations
 Q-)N: confirmations to buyer and vendors
```
*Figure 2 · Checkout saga. Solid arrows are in-process calls through a module’s public API. Open arrows travel through RabbitMQ. Per `ADR-0017`, `StartCheckout` returns `202 Accepted` so 3DS completes asynchronously via signed webhook; non-partial-capture Egyptian rails capture directly into Escrow on 3DS completion.*

**Steps**

1. The BFF forwards the click with an `Idempotency-Key`. A double click returns the first result instead of a second order.
2. Ordering checks `email_verified` from the fresh JWT/Identity API, asks Pricing for a frozen price snapshot (VAT-inclusive EGP + discounts + shipping), and stores it.
3. Ordering asks Inventory to reserve stock synchronously in deterministic `SkuId ASC` order. Inventory uses one conditional UPDATE, so quantity never goes negative and deadlocks are avoided.
4. Payments initiates the provider transaction using its own idempotency key and returns `202 Accepted` with the 3DS token/redirect. On non-partial-capture Egypt rails (Meeza, wallets, Fawry), funds capture directly into `EscrowLiability` upon 3DS completion (`ADR-0017`).
5. When the signed provider webhook confirms payment, `PaymentAuthorized` returns to Ordering, which creates the SubOrders and writes `OrderGroupPlaced` to the outbox in the same transaction. If the `OrderGroup` already expired, Ordering/Payments triggers automatic void/refund (`LatePaymentAuthorized`).
6. Inventory commits the reservations. Notifications tells the buyer and each vendor.

## Checkout failure variants

```mermaid
sequenceDiagram
 autonumber
 participant O as Ordering
 participant I as Inventory
 participant Y as Payments
 participant P as Pricing
 participant Q as RabbitMQ
 O->>I: Reserve stock
 alt not enough stock
  I-->>O: StockReservationFailed
  O->>O: OrderGroup Rejected, nothing to undo
 else reserved
  I-->>O: reservation ids
  O->>Y: AuthorizePayment
  alt payment declined
   Y-)Q: PaymentFailed
   Q-)O: PaymentFailed
   O->>I: ReleaseReservation
   O->>P: RevertCouponRedemption
  else buyer abandons or 3DS times out
   Note over I: reservation TTL passes
   I-)Q: ReservationExpired
   Q-)O: ReservationExpired
   O->>Y: VoidAuthorization if one exists
   O->>O: cancel pending OrderGroup
  else authorized after expiry
   Y-)Q: LatePaymentAuthorized
   Q-)Y: void it automatically
  end
 end
```
*Figure 3 · What can go wrong during checkout. Every step has a compensation, so no path leaves stock held or money authorized without an order.*

**Steps**

1. **No stock**: nothing was changed yet, so the order is rejected and the buyer sees which lines are unavailable.
2. **Declined card**: Ordering releases the reservation and reverts any coupon redemption, so a capped coupon is not burned.
3. **Abandoned or timed out**: a Hangfire job expires reservations in batches (`FOR UPDATE SKIP LOCKED`). `ReservationExpired` cancels the pending order and voids any authorization.
4. **Late success**: the provider authorizes after the reservation expired. Payments voids it, so the buyer is never charged for an order that does not exist.

## Fulfillment, delivery and settlement

```mermaid
sequenceDiagram
 autonumber
 actor V as Vendor
 participant O as Ordering
 participant F as Fulfillment
 participant C as Courier
 participant Y as Payments
 participant H as Hangfire
 participant N as Notifications
 V->>O: ConfirmSubOrder then PackOrder
 O-)N: OrderPacked
 V->>F: CreateShipment
 F->>C: book and get label
 F-)Y: ShipmentCreated
 Y->>Y: capture payment, ledger Buyer to Escrow
 O-)N: OrderShipped
 C-)F: webhook in transit
 C-)F: webhook delivered
 F-)O: ShipmentDelivered
 O->>O: state Delivered, return window starts
 H->>O: window closed job after 14 days
 O-)Y: ReturnWindowClosed
 Y->>Y: release escrow, charge commission, credit vendor
 Y-)N: EscrowReleased
```
*Figure 4 · From packing to the vendor’s balance. Capture happens at shipment. Escrow releases only after the return window.*

**Steps**

1. The vendor confirms and packs. The buyer is notified at each step.
2. Creating the shipment books the courier. `ShipmentCreated` makes Payments capture the authorized amount and post a balanced ledger entry from Buyer to Escrow.
3. Courier webhooks are signature-checked and deduplicated by event id in the inbox before they change anything.
4. `ShipmentDelivered` moves the SubOrder to Delivered and starts the return window timer.
5. A Hangfire job closes the window and Ordering publishes `ReturnWindowClosed`. Payments then releases escrow, charges the commission at the rate snapshotted at order time, and credits the vendor.

## Cancel, return, refund and restock

### 5.1 Buyer cancels

```mermaid
sequenceDiagram
 autonumber
 actor B as Buyer
 participant O as Ordering
 participant Q as RabbitMQ
 participant Y as Payments
 participant I as Inventory
 participant P as Pricing
 participant N as Notifications
 B->>O: CancelOrder with reason
 O->>O: check state allows cancel
 alt Pending, Confirmed or Packed
  O-)Q: OrderCancelled
 else Shipped or later
  O-->>B: 409 use the return flow
 end
 Q-)Y: OrderCancelled
 Y->>Y: void authorization or refund if captured
 Q-)I: OrderCancelled
 I->>I: release reservation, stock available again
 Q-)P: OrderCancelled
 P->>P: revert coupon redemption
 Q-)N: cancellation notice to buyer and vendor
```
*Figure 5 · Cancellation fan-out. One event, three independent compensations. Each consumer is idempotent.*

**Steps**

1. The aggregate decides whether cancel is legal. The handler only reports the result.
2. `OrderCancelled` is published once and every interested module reacts on its own.
3. Payments voids an authorization (no money moved) or refunds a capture. Inventory frees the units. Pricing returns the coupon use.

### 5.2 Return, restock and refund

```mermaid
sequenceDiagram
 autonumber
 actor B as Buyer
 participant O as Ordering
 actor V as Vendor
 participant F as Fulfillment
 participant I as Inventory
 participant Y as Payments
 participant Q as RabbitMQ
 B->>O: RequestReturn with reason and photos
 O->>O: window open, state ReturnRequested
 V->>O: ApproveReturn or reject
 O-)F: create return shipment
 F-)O: ReturnReceived
 V->>I: inspect item
 alt good condition
  I->>I: RestockItem, available again
 else damaged
  I->>I: move to damaged bucket, no restock
 end
 O-)Q: ReturnCompleted with refund amount
 Q-)Y: ReturnCompleted
 alt escrow still held
  Y->>Y: refund buyer from escrow, reversal entry
 else escrow already released
  Y->>Y: refund, debit vendor balance, claw back commission
 end
 Y-)Q: RefundIssued
```
*Figure 6 · Return, restock decision and refund. Restock and refund are independent decisions: the item’s condition decides stock, the return reason decides money.*

**Steps**

1. A return can be requested only while the window is open. Otherwise Ordering answers with a ProblemDetails explaining why.
2. The vendor approves or rejects. A rejection returns the SubOrder to Delivered and opens a dispute path for Support.
3. After the item arrives, inspection decides stock: good items are restocked, damaged items go to a damaged bucket and never become sellable.
4. Payments refunds in proportion, including a proportional commission reversal. Ledger entries are never edited, only reversed with new entries.
5. If escrow was already released, the refund is taken from the vendor’s balance. A negative balance is recovered from future payouts.

### 5.3 All variants at a glance

| Case | State when it happens | Money | Stock |
|---|---|---|---|
| Stock unavailable at checkout | Before order exists | None | None held |
| Payment declined | Pending | None captured, coupon reverted | Reservation released |
| Abandoned or 3DS timeout | Pending | Void any authorization | Released by TTL |
| Payment succeeds after expiry | Cancelled | Auto void | Already released |
| Buyer cancels before packing | Confirmed, Packed | Void authorization | Released |
| Vendor cancels (out of stock) | Confirmed, Packed | Void, vendor score penalty | Released, vendor corrects stock |
| Partial line cancel | Before Shipped | Partial void or refund | Only those units released |
| Delivery fails, returned to sender | Shipped | Full refund minus agreed fees | Restock after inspection |
| Return, item good | Delivered, window open | Refund | Restocked |
| Return, item damaged | Delivered, window open | Refund per policy, vendor claim if fault | Damaged bucket, no restock |
| Return after escrow release | Completed | Vendor balance debited, commission clawed back | As inspected |
| Return rejected | ReturnRequested | None | None |
| Chargeback or dispute | Any after capture | Payout held, evidence submitted | Unchanged until decision |
| Duplicate webhook or message | Any | Ignored by inbox | Unchanged |

## Support, Finance and payouts

### 6.1 Support refund decision

```mermaid
flowchart TD
 A["Support agent opens refund request"] --> B{"Order state"}
 B -->|"Not delivered"| C["Use the cancel flow"]
 B -->|"Delivered, window open"| D{"Amount within agent limit"}
 B -->|"Window closed"| E["Escalate to Finance as goodwill refund"]
 D -->|"Yes"| F["Refund command, vendor balance debited"]
 D -->|"No"| G["Second approval by senior support"]
 G --> F
 E --> H["Platform absorbs cost, ledger expense account"]
 F --> I["RefundIssued event, notify buyer"]
 H --> I
```
*Figure 7 · Who may refund what. Limits are policy data, and every decision is written to the audit stream.*

### 6.2 Payout batch with four-eyes approval

```mermaid
sequenceDiagram
 autonumber
 participant H as Hangfire
 participant Y as Payments
 actor F as Finance officer
 actor G as Second approver
 participant X as Provider or bank
 participant N as Notifications
 H->>Y: nightly BuildPayoutBatch
 Y->>Y: sum vendor balances above threshold, skip suspended
 F->>Y: ReviewBatch
 G->>Y: ApprovePayoutBatch
 Y->>X: send payouts with batch idempotency key
 X-->>Y: result per vendor
 Y->>Y: ledger VendorPayable to ProviderClearing
 Y-)N: PayoutSent or PayoutFailed
 H->>Y: daily reconcile provider report with ledger
```
*Figure 8 · Payout and reconciliation. The person who builds or reviews a batch cannot be the one who approves it.*

**Steps**

1. A Hangfire recurring job builds the batch from vendor balances. Suspended vendors and changed bank details inside the cooling-off period are skipped.
2. Finance reviews, then a different officer approves. Step-up MFA is required for the approval.
3. Payments sends the batch with an idempotency key, so a retry never pays twice. Failures become `PayoutFailed` and return the money to the vendor balance.
4. A daily reconciliation job compares the provider report with the ledger. Any difference raises an alert and a ticket.

> **Next.** Part 3 goes deep on event storming: boards, aggregates, policies and read models.
