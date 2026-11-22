# Actor lifecycles

How the guest, buyer and vendor meet the system. Sequence diagrams are Mermaid.

## Actors and the buyer account lifecycle

| Actor | Entry point | Main modules touched |
|---|---|---|
| Guest | Storefront, no login | Catalog, Ordering (guest cart) |
| Buyer | Storefront after login | Identity, Ordering, Payments, Reviews |
| Vendor owner and staff | Vendor portal | Vendors, Catalog, Inventory, Pricing, Fulfillment |
| Admin, Support, Finance | Admin portal | Vendors, Catalog, Payments, Reporting |

### 1.1 Buyer account states

```mermaid
stateDiagram-v2
 [*] --> Anonymous
 Anonymous --> Unverified: register
 Unverified --> Verified: verify email
 Verified --> Active: first login
 Active --> MfaProtected: enrol TOTP or passkey
 MfaProtected --> Active: factor removed
 Active --> Locked: repeated failed logins
 Locked --> Active: lockout ends or password reset
 Active --> Suspended: admin action
 Suspended --> Active: reinstated
 Active --> PendingDeletion: delete request
 PendingDeletion --> Anonymized: grace period ends
 Anonymized --> [*]
```
*Figure 1 · Buyer account lifecycle. Every transition is an Identity domain event, so other modules can react.*

**What each state means**

1. **Anonymous**: no account. Only a guest cart exists, tied to a signed cookie.
2. **Unverified**: the account exists in Keycloak. Browsing works, checkout is blocked.
3. **Verified, then Active**: the first successful login creates the server-side session.
4. **MfaProtected**: a second factor is enrolled, so sensitive actions require step-up.
5. **Locked or Suspended**: temporary by brute-force detection, or deliberate by an admin. Both revoke live sessions.
6. **PendingDeletion, then Anonymized**: personal data is erased, while orders and ledger entries stay with the identity removed.

## Guest opens the website or app

```mermaid
sequenceDiagram
 autonumber
 actor G as Guest
 participant W as Angular SPA
 participant B as BFF
 participant C as Catalog
 participant R as Redis
 participant D as PostgreSQL
 participant O as Ordering
 G->>W: open site
 W->>B: GET /bff/user
 B-->>W: anonymous
 W->>B: GET /api/catalog/listings
 B->>C: forward with rate limit
 C->>R: read cached page
 alt cache miss
  C->>D: Dapper keyset query on catalog schema
  D-->>C: rows
  C->>R: store with tags
 end
 C-->>W: listings
 G->>W: add item to cart
 W->>B: POST /api/cart/items
 B->>O: AddCartItem with guest cart id
 O-->>W: cart with price snapshot
```
*Figure 2 · First visit, browse and guest cart. No token exists in the browser at any point.*

**Steps**

1. The static SPA comes from the CDN. Product pages are server-rendered so search engines can read them.
2. The SPA asks the BFF who the user is, and the answer is “anonymous”.
3. Listing requests pass the BFF’s per-IP rate limit and reach Catalog’s query handler.
4. The handler reads Redis first. On a miss it runs one hand-written Dapper query with keyset pagination and caches the page with tags, so a `ProductPublished` event can invalidate it.
5. Adding to the cart calls Ordering, which creates a `Cart` aggregate that expires after 30 days and sets a signed `__Host-cart` cookie.
6. Prices in the cart come from Pricing through its public API and are checked again at checkout.

## Buyer: register, sign in, session, logout

### 3.1 Register and verify email

```mermaid
sequenceDiagram
 autonumber
 actor U as User
 participant B as BFF
 participant K as Keycloak
 participant I as Identity
 participant Q as RabbitMQ
 participant N as Notifications
 U->>B: click Register
 B->>K: redirect to registration
 K->>U: form with CAPTCHA
 U->>K: submit details
 K->>U: verification email
 K-)I: webhook UserRegistered
 I->>I: create UserProfile and outbox row
 I-)Q: UserRegistered
 Q-)N: send welcome message
 U->>K: open verification link
 K-)I: webhook EmailVerified
 I-)Q: EmailVerified
```
*Figure 3 · Registration. Open arrows are asynchronous: webhook or message.*

**Steps**

1. Registration happens on Keycloak’s hosted page, so passwords never pass through our API.
2. Responses never reveal whether an email already exists.
3. Keycloak calls Identity through a signed webhook. Identity creates its own `UserProfile` and writes `UserRegistered` to the outbox in the same transaction.
4. The outbox publisher sends the event to RabbitMQ, and Notifications sends a localized welcome message.
5. When the verification link is opened, `EmailVerified` unlocks checkout for this user.

### 3.2 Sign in with MFA and cart merge

```mermaid
sequenceDiagram
 autonumber
 actor U as User
 participant S as SPA
 participant B as BFF
 participant K as Keycloak
 participant O as Ordering
 U->>S: click Login
 S->>B: GET /bff/login
 B->>K: authorization request with PKCE
 K->>U: password form
 U->>K: credentials
 alt MFA required
  K->>U: TOTP or passkey challenge
  U->>K: code or assertion
 end
 K-->>B: authorization code
 B->>K: exchange code
 K-->>B: access, refresh and id tokens
 B->>B: store session in Redis, set cookie
 B->>O: MergeCart guest cart into user cart
 O-->>B: merged
 B-->>S: redirect to app
```
*Figure 4 · Login. Tokens stay on the server. The browser holds only an HttpOnly cookie.*

**Steps**

1. The BFF is a confidential client and uses Authorization Code with PKCE.
2. Failed attempts feed Keycloak’s brute-force detection, and after the threshold the account is locked for a time window.
3. Vendors, staff and admins always get the MFA challenge. Buyers get it once they enrol.
4. The browser receives only an HttpOnly `__Host-` session cookie.
5. Ordering merges the guest cart: the same SKU adds quantities within stock rules, and price snapshots are refreshed.

### 3.3 Refresh, reuse detection and immediate logout

```mermaid
sequenceDiagram
 autonumber
 participant S as SPA
 participant B as BFF
 participant A as API
 participant R as Redis
 participant K as Keycloak
 participant I as Identity
 S->>B: call with session cookie
 B->>K: refresh using RT1 near expiry
 K-->>B: new tokens, RT2 issued, RT1 revoked
 B->>A: request with JWT
 A->>R: check revoked sid and not-before
 R-->>A: clean
 A-->>S: response
 Note over K,I: attacker replays RT1
 K->>K: reuse detected, session killed
 K-)I: back-channel logout for sid
 I->>R: set revoked sid
 I-)I: raise SecurityIncident
 S->>B: next call
 B->>A: JWT with revoked sid
 A->>R: check
 R-->>A: revoked
 A-->>S: 401, SPA returns to login
```
*Figure 5 · Rotation, theft detection and revocation. The stolen session dies within seconds even though its JWT has not expired.*

**Steps**

1. Access tokens live 5 minutes. The BFF refreshes quietly, and every refresh rotates the refresh token.
2. Every API request checks the token’s `sid` and issue time against Redis, with a one to two second local cache.
3. If an old refresh token is presented again, Keycloak treats it as theft and ends the whole session.
4. Keycloak’s back-channel logout reaches Identity, which writes the revoked `sid` to Redis and raises a `SecurityIncident`.
5. The thief’s next request fails the Redis check within seconds.
6. The same path serves “log out everywhere”, password change and admin suspension, using a per-user `not-before` timestamp.

> **Trade-off.** One Redis lookup per request buys instant logout. If Redis is down, sensitive endpoints (payments, payouts, profile) fail closed and read-only browsing fails open with a short TTL.

## Vendor: apply, get approved, list products

### 4.1 Onboarding and approval

```mermaid
sequenceDiagram
 autonumber
 actor V as Vendor owner
 participant B as BFF
 participant VN as Vendors
 participant Q as RabbitMQ
 participant N as Notifications
 actor AD as Admin
 participant I as Identity
 V->>B: submit application and documents
 B->>VN: SubmitVendorApplication
 VN-)Q: VendorApplicationSubmitted
 Q-)N: notify reviewers
 AD->>VN: ApproveApplication
 VN->>VN: create Store, add owner as member
 VN-)Q: VendorApproved
 Q-)N: email the vendor
 Q-)I: grant VendorOwner role in Keycloak
 V->>B: sign in again with new role
 V->>VN: set store policies and invite staff
```
*Figure 6 · Vendor onboarding. Approval fans out to Notifications and Identity through events.*

**Steps**

1. The application is its own aggregate, `VendorApplication`, with documents and a review history.
2. Approval creates the `Store` aggregate and publishes `VendorApproved`.
3. Identity reacts by granting the role in Keycloak, and Notifications reacts by emailing the vendor.
4. Rejection stores a reason and allows re-application after a cooling period.
5. Staff invitations carry a role (catalog manager, packer, finance viewer) scoped to this store only.

### 4.2 Create and publish a product

```mermaid
sequenceDiagram
 autonumber
 actor V as Vendor
 participant C as Catalog
 actor AD as Admin
 participant Q as RabbitMQ
 participant I as Inventory
 participant P as Pricing
 participant R as Reporting
 V->>C: CreateProductDraft
 V->>C: SubmitForModeration
 C-)Q: ProductSubmitted
 AD->>C: ApproveProduct
 C->>C: status Published, listing visible
 C-)Q: ProductPublished
 Q-)I: create StockItems at zero
 Q-)P: create price list entries
 Q-)R: update catalog counters
 V->>I: AdjustStock plus 100
 V->>P: SetPrice
```
*Figure 7 · Product publishing. One event, three independent reactions.*

**Steps**

1. A draft can be saved incomplete. Submit validates mandatory attributes and returns ProblemDetails listing every violation.
2. Moderation approves or rejects with a reason, and only approved products become listings.
3. `ProductPublished` fans out: Inventory creates zero-quantity stock items, Pricing prepares price entries, Reporting updates counters.
4. A listing is buyable only with a price and available stock, so the vendor completes both after publishing.
5. If the store is later suspended, `VendorSuspended` makes Catalog hide every listing of that store.

> **Next.** Part 2 covers the full order lifecycle with every variant (cancel, refund, return, restock, expiry), plus Admin, Support, Finance and courier flows.
