# Pricing, promotions, commission, tiers and ads

Vendor-funded promotions. Ads: fixed placement fee and pay-per-click auction. Percentages are example values, configurable.

## Scope and decisions

This addendum defines the money-making and discount rules that earlier parts only mention: promotion types with worked examples, how discounts combine and who pays for them, commission and vendor tiers with concrete values, and the new **Ads** module. Percentages and thresholds are example values, configurable by an administrator.

| Decision | Choice | Consequence |
|---|---|---|
| Who pays for a discount | The vendor who creates the promotion | Discounts reduce the vendor’s sale price. The platform never subsidizes, so platform revenue is never negative on an order. |
| Ads payment | Both: fixed placement fee and pay-per-click auction | Two billing paths and one prepaid ad wallet, with separate ledger accounts for ad money. |
| Commission base | Net goods amount after discounts, excluding shipping | Commission follows what the buyer actually paid for the goods. |
| Platform-wide campaigns | Opt-in events: the platform sets dates and rules, vendors choose to join and fund their own discount | No platform-funded discounts. |

## Promotion types

| Type | Example | How the price is calculated | Options and rules |
|---|---|---|---|
| Percentage off | 20% off a product | Price times (1 minus 20%) | Date window, product or category scope, price floor |
| Fixed amount off | 100 off | Price minus 100, never below the floor | Per unit or per order |
| Buy 1 get 1 free | Buy 2, pay for 1 | In every group of 2, the cheapest is free | Repeats: 4 items give 2 free |
| Second at 50% | Buy 1, second at half price | In every group of 2, the cheaper item costs 50% | Same product or any product in the promotion’s set |
| Buy X get Y% off | Buy 3, 4th item 30% off | In every group of 4, the cheapest gets 30% off | Cheapest-first rule |
| Multi-buy price | 3 for 1000 | Each full group of 3 costs 1000 | Remaining items at normal price |
| Quantity tiers | 2+ gets 5%, 3+ gets 10%, 5+ gets 15% | The highest tier reached applies to all units | Tiers must not overlap |
| Basket threshold | Spend 1000, get 100 off | When this vendor’s subtotal reaches 1000 | Per vendor basket, never across vendors |
| Bundle | Shirt plus belt for 700 | When all items are present, the bundle price replaces their prices | A unit belongs to one bundle only |
| Free shipping | Free shipping above 500 | Shipping fee discounted | The vendor funds the shipping subsidy |
| Coupon code | SAVE20: 20% off, max 200, minimum basket 500 | Applied to the discounted subtotal | Global cap, per-user limit, expiry, store or category scope, stackable or not |
| First order | 15% off the first purchase | Applies when the buyer segment matches | One per buyer, checked atomically |
| Flash sale | Special price for 2 hours, limit 2 per buyer | Price replaces the base price | Time window, stock bucket, per-user limit |

```mermaid
flowchart TD
 A["Base price from the price list"] --> B["Item promotions: best exclusive one per line, plus stackable ones"]
 B --> C["Basket promotions: spend X get Y off, multi-buy, bundles"]
 C --> D["Coupon code on the discounted subtotal, if stacking is allowed"]
 D --> E["Shipping discount: free shipping rules"]
 E --> F["Price floor and maximum discount check"]
 F --> G["Allocate every discount to the lines pro rata"]
 G --> H["Freeze the price snapshot with funding set to vendor"]
```
*Figure 1 · How a price is calculated. The order of steps is fixed, so the same cart always gives the same price.*

**Steps**

1. Item promotions come first. In an exclusive group only the best for the buyer applies per line. Stackable ones add on top.
2. Basket promotions and bundles work on the result.
3. A coupon applies to the discounted subtotal and only if stacking is allowed.
4. Shipping discounts apply next, then a price floor and a maximum discount check (for example never more than 70% per line).
5. Every discount is allocated to lines pro rata and the result is frozen in the price snapshot.

### 2.1 Stacking rules

| Rule | Meaning |
|---|---|
| Stacking group | Each promotion is Exclusive (best one wins per line) or Stackable (adds to others). |
| Tie-breaking | Equal benefit: higher priority wins, then the earlier start date. |
| Coupons | One coupon per order. Percentage coupons may combine with promotions unless the promotion forbids it. Flash-sale items exclude coupons by default. |
| Floors and limits | The vendor sets a minimum price. The platform sets a maximum discount percentage and blocks some categories. |
| Rounding | All math in minor units. Any rounding remainder goes to the last line. |
| Scope | Every promotion discounts only its own vendor’s items. |

### 2.2 Worked example

| Step | Calculation | Result |
|---|---|---|
| Cart | 2 shirts at 500 each | 1000 |
| Promotion: second at 50% | Second shirt costs 250 | 750 (line 1: 500, line 2: 250) |
| Coupon SAVE10 (10%, stackable) | 10% of 750 is 75 | 675 total |
| Allocate the coupon pro rata | Line 1 gets 50, line 2 gets 25 | Line 1: 450, line 2: 225 |
| Commission at 10% of net goods | 10% of 675 | 67.5, so the vendor nets 607.5 |
| Buyer returns line 2 | Refund what was paid for that line | Refund 225, commission reversed 22.5, vendor debited 202.5 |

## Vendor-funded promotions: what it means for money

| Topic | Rule |
|---|---|
| Who bears the cost | The vendor. The discount lowers the amount credited to them. |
| Commission base | Net goods amount after discounts. Shipping fees are excluded. |
| Refunds and returns | Proportional to the net amount paid for the returned line, using the frozen allocation. |
| Budget caps | The vendor can cap redemptions or total discount value. Counters are updated atomically, so the cap is never exceeded. |
| Platform guardrails | Minimum price floor, maximum discount, blocked categories, per-buyer and per-device limits against abuse. |
| Platform campaigns | Opt-in events (for example a shopping festival). The platform defines rules such as a minimum discount, and vendors decide whether to join. |

> **Why vendor-funded is simple.** The platform’s revenue per order is always commission on a positive net amount. Discounts never create a platform loss, and refund math stays proportional.

## Commission, vendor tiers and plans

The commission rate for a line is resolved once, when the order is placed, and frozen in the snapshot:

> **Rate** = max(floor, category base rate − tier reduction − plan reduction). Charged on the net goods amount when escrow is released.

| Category | Base rate (example) |
|---|---|
| Electronics | 6% |
| Home and kitchen | 10% |
| Books | 8% |
| Fashion | 12% |
| Beauty | 14% |
| Groceries | 5% |

| Level | How it is earned (example, rolling 90 days) | Commission reduction |
|---|---|---|
| Bronze | Default for every new vendor | 0 points |
| Silver | 100+ orders, rating 4.3+, cancellations 3% or less, late shipments 5% or less, faulty returns 4% or less | 1 point |
| Gold | 500+ orders, rating 4.6+, cancellations 1.5% or less, late shipments 2% or less, faulty returns 2% or less | 2 points |

| Subscription plan | What it gives | Commission reduction |
|---|---|---|
| Basic | Free, standard tools | 0 points |
| Pro | Monthly fee, advanced analytics, bulk tools | 1 point |

Tier and plan are separate ideas: the tier rewards *performance*, the plan is a *purchase*. Example: Fashion 12% minus Silver 1 minus Pro 1 gives 10%. A global floor (for example 3%) and a minimum fee per item protect platform revenue.

```mermaid
flowchart TD
 A["Hangfire monthly job reads the last 90 days of metrics"] --> B{"Gold criteria met"}
 B -->|"Yes"| G["Gold"]
 B -->|"No"| C{"Silver criteria met"}
 C -->|"Yes"| S["Silver"]
 C -->|"No"| R["Bronze"]
 G --> E{"Lower than the current tier"}
 S --> E
 R --> E
 E -->|"Yes"| H["Grace: keep the current tier one more month and warn the vendor"]
 E -->|"No"| I["Apply now and publish VendorTierChanged"]
```
*Figure 2 · Monthly tier calculation. A downgrade gets one month of grace. Upgrades apply immediately.*

**Steps**

1. A Hangfire job computes each vendor’s metrics from Ordering, Reviews and Fulfillment events.
2. It picks the highest tier whose criteria are all met.
3. A lower result than today gives the vendor a warning and one more month.
4. A tier change affects new orders only. Existing orders keep their frozen rate.

## Ads: sponsored listings and placements

The new **Ads** module (core, because it is a revenue engine and handles money under concurrency) sells visibility to vendors in two ways.

| Placement | Where it appears | Model |
|---|---|---|
| Search sponsored slots | Top of search results, labeled Sponsored | Auction |
| Category top slots | Top of a category page | Auction |
| Related products | Product page “you may also like” | Auction |
| Homepage banner | Storefront home | Fixed fee, booked for a period |
| Category banner | Top of a category | Fixed fee, booked for a period |

|  | Fixed placement fee | Pay-per-click auction |
|---|---|---|
| What the vendor buys | A named slot for a period, for example the homepage banner for 7 days | Clicks on chosen products, keywords or categories |
| Price | Published price per slot and period | Vendor bid per click, with a daily budget |
| Conflict handling | One booking per slot and period, enforced by a unique constraint | Many competing campaigns, ranked per search |
| Billing | Charged at booking from the ad wallet. Pro rata refund if the platform cancels | Charged per valid click from the ad wallet, up to the daily budget |

### 5.1 How the auction ranks and charges

Rank score = bid × quality score. Quality combines relevance, rating, conversion rate and stock availability. The winner pays only the minimum needed to beat the next rank (second-price rule).

| Vendor | Bid | Quality | Rank score | Result |
|---|---|---|---|---|
| A | 2.00 | 0.8 | 1.60 | Wins, pays 1.5 / 0.8 + 0.01 = 1.89 |
| B | 1.50 | 1.0 | 1.50 | Second slot |
| C | 3.00 | 0.4 | 1.20 | Third slot. The highest bid does not win by itself |

```mermaid
sequenceDiagram
 autonumber
 actor S as Shopper
 participant C as Catalog search
 participant A as Ads
 participant W as AdWallet
 participant Y as Payments ledger
 S->>C: search for running shoes
 C->>A: GetSponsoredSlots for the query, 3 slots
 A->>A: filter eligible campaigns, rank by bid times quality
 A-->>C: winners with click tokens
 C-->>S: results with Sponsored labels
 S->>C: click a sponsored result
 C->>A: RecordClick with click token
 A->>A: validate token and deduplicate
 alt valid click and budget left
  A->>W: conditional debit of the click price
  A->>A: conditional update of the daily budget counter
  A-)A: record click charge for batched settlement
  Note over A,Y: periodic rollup (AdSpendSettled) posts AdWalletLiability to AdRevenue in Payments ledger
 else invalid click or budget exhausted
  A-->>C: no charge, InvalidClickDiscarded or campaign paused
 end
```
*Figure 3 · Search, click and charge. The Catalog asks Ads for winners synchronously, and money moves only on a valid click.*

**Steps**

1. Catalog calls the Ads public API with the query and number of free slots. The reply carries signed click tokens.
2. Results are blended, and every sponsored item is clearly labeled.
3. On a click, Ads validates the token and deduplicates (same user and ad in a short window, known bots).
4. Charging uses conditional updates on the wallet balance and the daily budget, so neither can go negative or over budget under concurrency.
5. The ledger records the move from the ad wallet to ad revenue.

### 5.2 Rules

| Rule | Detail |
|---|---|
| Eligibility | Only published, in-stock products from active vendors. A stock-out or suspension pauses the ad automatically. |
| Labeling and limits | Always labeled Sponsored, with a maximum number of sponsored items per page. |
| Ad wallet | Prepaid. The vendor tops up by card or transfers from their sales balance. |
| Ledger accounts | AdWalletLiability (money the platform holds for the vendor) and AdRevenue (earned on valid clicks or bookings). |
| Invalid clicks | Discarded and never charged, and counted in reports. |

### 5.3 Ads and promotion events

| Event | Raised when | Who reacts, and what they do |
|---|---|---|
| `AdTopUpPaid` | Payments confirms a wallet top-up | **Ads**: credit the ad wallet and publish AdWalletToppedUp |
| `AdWalletLow` | Balance below the vendor’s threshold | **Notifications**: warn the vendor<br>**Ads**: keep serving until zero |
| `CampaignActivated` | Vendor starts a campaign | **Catalog**: include it in sponsored eligibility<br>**Reporting**: campaign counters |
| `CampaignBudgetExhausted` | Daily budget used up | **Notifications**: tell the vendor<br>**Ads**: stop serving until reset |
| `CampaignPaused` | Vendor, stock-out or suspension | **Reporting**: pause reason |
| `PlacementBooked` | Fixed slot booked | **Payments**: charge booking fee to the ad wallet<br>**Catalog**: schedule the banner |
| `PlacementExpired` | Booked period ends | **Catalog**: remove the banner<br>**Reporting**: placement report |
| `AdClickCharged` | Valid click billed atomically in `Ads.AdWallet` | **Reporting**: spend and clicks *(Payments ledger settles via periodic batched `AdSpendSettled` per campaign to avoid per-click ledger write contention)* |
| `AdSpendSettled` | Periodic (e.g., hourly) campaign spend rollup | **Payments**: post balanced `AdWalletLiability` to `AdRevenue` journal entry |
| `InvalidClickDiscarded` | Click failed validation | **Reporting**: fraud report |
| `PromotionBudgetExhausted` | Promotion cap reached | **Catalog**: remove the badge<br>**Notifications**: tell the vendor |
| `VendorPlanChanged` | Vendor buys or leaves Pro | **Payments**: use the new reduction for new orders<br>**Notifications**: confirm |

## New user stories

- **US-PRC-02** [R2 Should, Pricing]: As a vendor, I want a buy one get one free promotion, so that I can clear stock.
  - **Given** 2 identical items in the cart **when** the promotion applies **then** I pay for one and the discount is allocated to the cheaper line
  - **Given** 4 items **when** the promotion applies **then** 2 are free (it repeats per group)

- **US-PRC-03** [R2 Should, Pricing]: As a vendor, I want the second item at 50% off, so that buyers add more to the cart.
  - **Given** 2 shirts at 500 **when** the promotion applies **then** the total is 750

- **US-PRC-04** [R2 Should, Pricing, Ordering]: As a vendor, I want a promo code giving 20% off with a maximum of 200 and a minimum basket of 500, so that I can run a campaign.
  - **Given** a basket of 400 **when** the buyer applies the code **then** it is refused with the reason
  - **Given** a basket of 2000 **when** the buyer applies the code **then** the discount is 200, not 400

- **US-PRC-05** [R2 Should, Pricing]: As the platform, I want clear stacking rules, so that discounts never combine in surprising ways.
  - **Given** an exclusive promotion and a stackable one **when** both match a line **then** the best exclusive plus the stackable apply
  - **Given** a flash-sale item and a coupon **when** the buyer applies the coupon **then** the coupon is refused for that item

- **US-PRC-06** [R2 Should, Pricing, Payments]: As a vendor, I want returns to refund the exact discounted amount, so that accounting stays correct.
  - **Given** an order with a coupon **when** one line is returned **then** the refund equals that line’s allocated net amount and commission is reversed proportionally

- **US-VEN-04** [R2 Should, Vendors]: As a vendor, I want clear tier criteria and a grace month, so that I can plan.
  - **Given** a vendor below Silver criteria **when** the monthly job runs **then** they keep the tier for one more month and are warned

- **US-VEN-05** [R2 Should, Vendors, Payments]: As a vendor, I want to subscribe to Pro, so that I pay less commission.
  - **Given** an active Pro plan **when** a new order is placed **then** the frozen rate includes the plan reduction

- **US-ADS-01** [R2 Should, Ads]: As a vendor, I want to book the homepage banner for 7 days, so that I get visibility.
  - **Given** an available slot **when** I book it **then** it is reserved and charged
  - **Given** the slot is already booked **when** I try to book it **then** I get a conflict response

- **US-ADS-02** [R2 Should, Ads, Catalog]: As a vendor, I want a pay-per-click campaign with a bid and a daily budget, so that I control spend.
  - **Given** a running campaign **when** a shopper clicks a sponsored result **then** I am charged the second-price amount

- **US-ADS-03** [R2 Should, Ads]: As a vendor, I want my daily budget never exceeded, so that I am not overcharged.
  - **Given** 1 click of budget left **when** 50 shoppers click at once **then** exactly one click is charged

- **US-ADS-04** [R2 Should, Ads]: As the platform, I want invalid clicks discarded, so that vendors are not charged for fraud.
  - **Given** two clicks from the same session on one ad within the window **when** both arrive **then** only the first is charged

## Impact on modules and the solution tree

| Module | Change |
|---|---|
| Ads (new, core, schema ads) | Campaigns, placement bookings, ad wallet, auction, clicks, quality score |
| Pricing | New discount strategies, stacking groups, line allocation, funding set to vendor, promotion budget counters |
| Payments | New Commission feature (category rates, rate resolution), ad wallet ledger accounts, AdTopUpPaid event |
| Vendors | Subscription plans, tier criteria values, VendorPlanChanged |
| Catalog | Calls Ads for sponsored slots, schedules banners |
| Ordering | Snapshot stores allocated discounts per line and the frozen commission rate per line |
| Reporting | Promotion performance, ad spend and click reports |
| Notifications | Budget exhausted, wallet low, tier changes, plan changes |

### The new Ads module

### Additions to Pricing, Payments and Vendors

> **Where this fits.** Ads is a new core module with its own schema `ads`. It talks to Catalog through a synchronous public API for serving, and to everything else through events. Catalog, Pricing, Payments and Vendors keep their boundaries.
