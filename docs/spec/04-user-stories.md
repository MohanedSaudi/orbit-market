# User stories (Release 1 and 2)

Stories with Given, when, then criteria. Pricing, vendor plan and ads stories are in 06-pricing-promotions-ads.md.

## How stories are written, and the story map

Each story follows *As a role, I want a capability, so that a benefit* and is kept small enough to finish in a sprint, independent, testable and valuable. Acceptance criteria use Given, when, then and become automated tests. Every card shows its release and the modules it touches.

```mermaid
flowchart LR
 subgraph A1["Discover"]
  direction TB
  s1["US-CAT-02 Filter"]:::r1
  s2["US-CRT-01 Guest cart"]:::r1
 end
 subgraph A2["Join"]
  direction TB
  s3["US-IAM-01 Register"]:::r1
  s4["US-IAM-02 MFA"]:::r1
  s5["US-VEN-01 Apply"]:::r1
  s6["US-VEN-02 Approve"]:::r1
 end
 subgraph A3["Sell"]
  direction TB
  s7["US-CAT-01 Publish"]:::r1
  s8["US-INV-01 No overselling"]:::r1
  s9["US-VEN-03 Vendor tiers"]:::r2
 end
 subgraph A4["Buy"]
  direction TB
  s10["US-ORD-01 Place order"]:::r1
  s11["US-INV-02 Expiry"]:::r1
  s12["US-PRC-01 Coupon cap"]:::r2
  s13["US-INV-03 Flash limit"]:::r2
 end
 subgraph A5["Fulfill"]
  direction TB
  s14["US-ORD-03 Pick list"]:::r1
  s15["US-ORD-04 Partial cancel"]:::r2
 end
 subgraph A6["Cancel and return"]
  direction TB
  s16["US-ORD-02 Cancel"]:::r1
  s17["US-ORD-05 Return"]:::r2
 end
 subgraph A7["Settle"]
  direction TB
  s18["US-PAY-01 Escrow"]:::r1
  s19["US-PAY-04 Four eyes"]:::r2
 end
 subgraph A8["Operate"]
  direction TB
  s20["US-IAM-03 Sessions"]:::r1
  s21["US-PAY-02 Webhooks"]:::r1
  s22["US-RPT-01 Dashboards"]:::r1
 end
 A1 --> A2 --> A3 --> A4 --> A5 --> A6 --> A7 --> A8
 classDef r1 fill:#80cbc4,stroke:#00695c,color:#111
 classDef r2 fill:#9fa8da,stroke:#3949ab,color:#111
```
*Figure 1 · Story map by user activity. Backbone left to right is the user’s journey. Teal stories are Release 1 (Must), indigo are Release 2 (Should).*

**Steps**

1. Read left to right to follow a buyer or vendor through the product.
2. Read top to bottom within an activity to see the stories that make it possible, in priority order.
3. A release is a horizontal slice: Release 1 is the thinnest journey that earns money safely.

## Identity and access

- **US-IAM-01** [R1 Must, Identity, Notifications]: As a guest, I want to register and verify my email, so that I can place orders.
  - **Given** a new email **when** I submit valid data **then** an account is created, a verification email is sent and checkout stays blocked until verified
  - **Given** an email that already exists **when** I register **then** the response is identical to a new registration (no account enumeration)

- **US-IAM-02** [R1 Must, Identity]: As a buyer, I want to enrol TOTP or a passkey, so that my account is safer.
  - **Given** I am signed in **when** I confirm a valid code **then** MFA is required from the next login and 10 single-use recovery codes are shown once

- **US-IAM-03** [R1 Must, Identity, Redis]: As a buyer, I want to see and revoke my sessions, so that a lost phone cannot access my account.
  - **Given** two active sessions **when** I revoke one **then** its tokens are rejected within 5 seconds and its refresh token is dead

- **US-IAM-04** [R1 Must, Identity]: As the platform, I want refresh token reuse detected, so that stolen tokens are neutralised.
  - **Given** a rotated refresh token **when** it is presented again **then** the whole session is revoked and a SecurityIncident is raised

- **US-IAM-05** [R1 Must, Payments, Identity]: As a vendor owner, I want to be asked for MFA before changing bank details, so that a hijacked session cannot redirect my money.
  - **Given** I signed in with a password only **when** I change payout bank details **then** I must pass MFA first, and payouts to the new account wait for the cooling-off period

```mermaid
sequenceDiagram
 autonumber
 actor V as Vendor owner
 participant S as SPA and BFF
 participant A as Payments API
 participant K as Keycloak
 V->>S: change payout bank details
 S->>A: PUT bank details with JWT
 A->>A: policy needs acr level 2 and recent auth
 A-->>S: 401 insufficient user authentication
 S->>K: re-authenticate with acr_values and max_age
 K->>V: MFA challenge
 V->>K: code or passkey
 K-->>S: new token with acr level 2
 S->>A: retry request
 A->>A: apply change and start cooling-off period
 A-->>V: accepted, payouts to the new account wait
```
*Figure 2 · Step-up MFA for a sensitive action. The API asks for a stronger proof, and the SPA gets it from Keycloak without a full logout.*

**Steps**

1. The endpoint policy requires authentication level 2 obtained recently.
2. The API answers 401 with a step-up hint instead of 403.
3. The BFF re-authenticates with the required level and max age, then retries the original request.
4. The change is applied, and the cooling-off period protects the payout account.

## Vendors and catalog

- **US-VEN-01** [R1 Must, Vendors, Notifications]: As a prospective vendor, I want to submit my business documents, so that I can be approved to sell.
  - **Given** complete documents **when** I submit **then** the application is Pending and reviewers are notified
  - **Given** a mandatory document is missing **when** I submit **then** the response lists each missing item as ProblemDetails

- **US-VEN-02** [R1 Must, Vendors, Identity]: As an admin, I want to approve or reject an application with a reason, so that vendors are vetted and informed.
  - **Given** a pending application **when** I approve **then** a Store exists, the owner gets the VendorOwner role and receives an email

- **US-VEN-03** [R2 Should, Vendors]: As a vendor, I want a performance tier, so that good service lowers my commission.
  - **Given** monthly metrics **when** the tier job runs **then** new orders use the new rate and existing orders keep their snapshot

- **US-CAT-01** [R1 Must, Catalog]: As a catalog manager, I want to create a product with variants and publish it after moderation, so that buyers can find it.
  - **Given** a draft missing mandatory attributes **when** I submit **then** I get ProblemDetails listing each violation
  - **Given** an approved product **when** it is published **then** listing, stock and price entries are created by events

- **US-CAT-02** [R1 Must, Catalog, Redis]: As a buyer, I want to filter by category, price, brand and rating, so that I find items quickly.
  - **Given** a large catalog **when** I apply filters **then** the first page returns in under 150 ms at p95 with keyset pagination

## Inventory and cart

- **US-INV-01** [R1 Must, Inventory]: As a vendor, I want stock never to go negative, so that I never cancel for stock-outs.
  - **Given** 1 unit left **when** 100 buyers check out at once **then** exactly one reservation succeeds and 99 receive out-of-stock

- **US-INV-02** [R1 Must, Inventory, Ordering, Hangfire]: As the platform, I want unpaid reservations to expire after 10 minutes, so that stock returns to sale.
  - **Given** an unpaid reservation **when** 10 minutes pass **then** the stock is available again and the pending order is cancelled

- **US-INV-03** [R2 Should, Inventory]: As the platform, I want a per-buyer limit during flash sales, so that one buyer cannot take all the stock.
  - **Given** a limit of 2 per buyer **when** I try to reserve 3 **then** I get a limit error and nothing is reserved

- **US-CRT-01** [R1 Must, Ordering]: As a guest, I want my cart kept when I sign in, so that I do not lose my selection.
  - **Given** a guest cart with 2 items **when** I sign in **then** the items merge with my saved cart and prices are refreshed

```mermaid
sequenceDiagram
 autonumber
 participant B1 as Buyer 1
 participant B2 as Buyer 2
 participant I as Inventory
 participant D as PostgreSQL
 B1->>I: Reserve 1 unit
 B2->>I: Reserve 1 unit
 I->>D: UPDATE reserved plus 1 WHERE available at least 1
 I->>D: UPDATE reserved plus 1 WHERE available at least 1
 D-->>I: 1 row affected
 D-->>I: 0 rows affected
 I-->>B1: reserved
 I-->>B2: out of stock
```
*Figure 3 · Why two buyers never get the last unit. The database arbitrates, not application code, so it holds across any number of API instances.*

**Steps**

1. Both requests send the same conditional UPDATE.
2. PostgreSQL serializes them on the row. The first update matches, the second matches no row.
3. Zero rows affected is the out-of-stock signal, so there is no read-then-write gap.

## Checkout and orders

- **US-ORD-01** [R1 Must, Ordering, Pricing, Inventory, Payments]: As a buyer, I want to pay for items from several vendors in one checkout, so that buying is simple.
  - **Given** a valid cart **when** I confirm **then** one order group with one sub-order per vendor exists, stock is reserved and payment is authorized
  - **Given** I double-click confirm **when** both requests arrive **then** only one order group exists

- **US-ORD-02** [R1 Must, Ordering, Payments, Inventory]: As a buyer, I want to cancel before packing, so that I am not charged for unwanted items.
  - **Given** a Confirmed order **when** I cancel **then** the authorization is voided, stock is released and I get a confirmation
  - **Given** a Shipped order **when** I cancel **then** I get 409 with a pointer to the return flow

- **US-ORD-03** [R1 Must, Ordering]: As a vendor packer, I want a pick list of confirmed orders, so that I pack efficiently.
  - **Given** confirmed orders **when** I open the pick list **then** I see only my store’s lines, oldest first

- **US-ORD-04** [R2 Should, Ordering, Payments]: As a vendor, I want to cancel one line for stock-out, so that the rest of the order still ships.
  - **Given** an order with 3 lines **when** I cancel 1 **then** only that line is voided and the other two proceed

- **US-ORD-05** [R2 Should, Ordering, Fulfillment]: As a buyer, I want to return an item within 14 days of delivery, so that I get my money back for faulty goods.
  - **Given** a delivered order inside the window **when** I request a return **then** the vendor is notified
  - **Given** the window has closed **when** I request a return **then** I get ProblemDetails explaining the deadline

```mermaid
flowchart TD
 A["POST with Idempotency-Key"] --> B{"Key seen before"}
 B -->|"No"| C["Store key, hash and status InProgress"]
 C --> D["Run command and save response"] --> E["Mark Completed and return result"]
 B -->|"Yes"| F{"Same request hash"}
 F -->|"No"| G["422 key reused with a different payload"]
 F -->|"Yes"| H{"Status"}
 H -->|"Completed"| I["Return the stored response"]
 H -->|"InProgress"| J["409 with Retry-After"]
```
*Figure 4 · Idempotency decision. The same key and payload returns the same answer, and a concurrent duplicate waits instead of running twice.*

**Steps**

1. The first request stores the key, a hash of the payload and status InProgress.
2. A repeat with the same hash returns the stored response once it is Completed.
3. A repeat while still running gets 409 with Retry-After.
4. The same key with a different payload is a client bug and gets 422.

## Payments and settlement

- **US-PAY-01** [R1 Must, Payments, Ordering]: As a vendor, I want funds released after the return window, so that I am paid for delivered goods.
  - **Given** a delivered order **when** the return window closes **then** escrow is released, commission is charged and my balance is credited

- **US-PAY-02** [R1 Must, Payments]: As the platform, I want duplicate provider webhooks ignored, so that money never moves twice.
  - **Given** the same provider event twice **when** both arrive **then** the ledger changes once

- **US-PAY-03** [R1 Must, Payments, Hangfire]: As a finance officer, I want a daily reconciliation, so that discrepancies are caught.
  - **Given** yesterday’s provider report **when** reconciliation runs **then** any difference raises an alert and a ticket

- **US-PAY-04** [R2 Should, Payments]: As the company, I want payouts approved by two people, so that one person cannot send money alone.
  - **Given** a built batch **when** its reviewer tries to approve **then** it is refused
  - **Given** a different officer **when** approves with step-up MFA **then** the batch is sent with an idempotency key

```mermaid
flowchart TD
 A["Provider webhook arrives"] --> B{"Signature valid and timestamp fresh"}
 B -->|"No"| C["401 and security log"]
 B -->|"Yes"| D{"Event id already in inbox"}
 D -->|"Yes"| E["200 OK and ignore the duplicate"]
 D -->|"No"| F["Insert inbox row and apply to PaymentIntent in one transaction"]
 F --> G["Post ledger entry and publish event through the outbox"] --> H["200 OK"]
```
*Figure 5 · Safe webhook handling. Verification, deduplication and processing happen in this order, inside one transaction.*

**Steps**

1. Reject anything with a bad signature or an old timestamp.
2. Look up the provider event id in the inbox table, which has a unique constraint.
3. Apply the change and write the inbox row in the same transaction, so a crash cannot lose or repeat it.
4. Ledger entries are posted and events go through the outbox.

## Promotions, reviews, reporting and admin

- **US-PRC-01** [R2 Should, Pricing]: As an admin, I want a coupon with a global cap, so that campaign cost is bounded.
  - **Given** a cap of 1,000 **when** 2,000 buyers redeem at once **then** exactly 1,000 succeed and the rest see exhausted

- **US-REV-01** [R2 Should, Reviews]: As a buyer of a delivered item, I want to leave a review, so that others benefit.
  - **Given** a delivered line **when** I submit a review **then** it is held for moderation and counts once per order line

- **US-RPT-01** [R1 Must, Reporting]: As a vendor owner, I want a dashboard of sales and payout forecast, so that I can plan.
  - **Given** sales today **when** I open the dashboard **then** figures are at most 60 seconds old and show an as-of time

- **US-RPT-02** [R1 Must, Payments]: As a finance officer, I want a trial balance as of any date, so that I can close the books.
  - **Given** any date **when** I request the report **then** debits equal credits and the numbers come from the ledger

- **US-ADM-01** [R2 Should, Identity, Audit]: As a support agent, I want to impersonate a buyer with a reason, so that I can reproduce their problem.
  - **Given** an agent **when** starts impersonation **then** a reason is required and every action is audited with both identities

```mermaid
sequenceDiagram
 autonumber
 participant O as Ordering
 participant P as Pricing
 participant D as PostgreSQL
 O->>P: RedeemCoupon for buyer
 P->>D: UPDATE coupons SET used plus 1 WHERE used below cap
 alt a row was updated
  P->>D: INSERT redemption unique per coupon and user
  P-->>O: redeemed
 else no row updated
  P-->>O: coupon exhausted
 end
 Note over O,P: a later payment failure sends RevertCoupon and used minus 1
```
*Figure 6 · Capped coupon under concurrency. One conditional update is the cap, so no lock or retry loop is needed.*

**Steps**

1. The counter row is updated only while used is below the cap.
2. A unique constraint on coupon and user enforces the per-user limit.
3. If payment later fails, the redemption is reverted so capped coupons are not wasted.

## Definition of Ready and Done

| Definition of Ready | Definition of Done |
|---|---|
| Story follows the role, want, benefit form<br>Acceptance criteria written as given, when, then<br>Modules touched and events named<br>Security and privacy impact noted<br>Small enough for one sprint | Acceptance criteria automated and green<br>Domain unit tests, handler and integration tests added<br>Architecture tests pass, analyzers clean<br>Logs, metrics and traces added for the new path<br>OpenAPI and AsyncAPI updated, runbook if operational |

> **Next.** Part 5 explains every design decision: why each module is core, supporting or generic, and why each concept is an aggregate or a value object.
