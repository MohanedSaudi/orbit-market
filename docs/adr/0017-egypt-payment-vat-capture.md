# ADR-0017: Egypt/MENA Payment Rails, Multi-Vendor Capture, Multi-Decimal Currency & 14% VAT

- **Status:** Accepted
- **Date:** 2026-11-24
- **Task:** `ORB-001`
- **Spec references:** `docs/spec/00-overview.md`, `docs/spec/02-order-flows.md`, `docs/spec/07-decisions.md` (§3.1–§3.2), `docs/plans/gemini/architecture-review.md` (`AR-02`, `ASM-01`–`ASM-03`)

## Context

Orbit Market launches in **Egypt** and scales across **MENA**. The original specification models one `PaymentIntent` per multi-vendor `OrderGroup` (`07-decisions.md` §3.1) with authorization at checkout and capture per vendor `ShipmentCreated` (`02-order-flows.md` Fig 4), without specifying currency minor-unit exponents, Egypt VAT, or Cash on Delivery (COD).

In Egypt/MENA:
1. Regional rails (Paymob: Meeza cards, Vodafone Cash / mobile wallets, Fawry) do **not** support multiple partial captures on one authorization, and local Visa/Mastercard acquirers typically expire authorizations after 5–7 days (shorter than multi-vendor fulfillment SLAs).
2. Egyptian B2C law requires **VAT-inclusive** display prices (14% standard rate; exempt categories such as basic groceries/books).
3. MENA expansion in Release 3 includes 3-decimal currencies (KWD, BHD, OMR) alongside 2-decimal currencies (EGP, SAR, AED).
4. COD represents 50–70% of Egypt e-commerce volume, but adds courier cash reconciliation and fraud complexity that risks delaying Release 1.

## Decisions

| # | Area | Frozen Decision |
|---|---|---|
| 1 | **Payment Provider & Capture Mode** | Integrate **Paymob** (stub/sandbox in Sprints 4–6, live sandbox in Sprint 7) behind `IPaymentProviderGateway` ACL. `PaymentIntent` supports two modes declared by the payment method:<br>• **Capture-at-checkout into Escrow (R1 default for Meeza, wallets, Fawry, and non-partial-capture card acquirers):** Full `OrderGroup` total is captured immediately after 3DS into `EscrowLiability`; pre-shipment cancellations issue partial/full refunds from Escrow.<br>• **Auth-then-capture-at-shipment:** Used only when the configured card acquirer is verified to support multi-partial capture within SLA. `OnShipmentCreatedHandler` checks `PaymentIntent.Status` idempotently (no double-capture if already captured into Escrow). |
| 2 | **Checkout 3DS Semantics (`AR-03`)** | `StartCheckout` executes `PriceCart` → `ReserveStock` → `InitiatePayment` synchronously and returns **HTTP `202 Accepted`** with `OrderGroupId` (`Pending`) and 3DS redirect/client token. `PaymentAuthorized` / `PaymentCaptured` / `PaymentFailed` arrive asynchronously via signed, inbox-deduplicated provider webhook to advance or compensate the saga. |
| 3 | **Currency & `Money` Precision** | Release 1 operates in single currency **EGP** (piastres, exponent `2`). `Orbit.BuildingBlocks.Domain.Money` stores integer `MinorUnits` plus `Currency` with ISO-4217 decimal exponents (`EGP=2`, `SAR=2`, `AED=2`, `KWD=3`, `BHD=3`, `OMR=3`) from Day 1 so MENA R3 expansion requires zero domain rewrite. |
| 4 | **Egypt 14% VAT & ETA E-Invoicing** | B2C catalog/cart prices are **VAT-inclusive** (default 14% Egypt standard, configurable per category for VAT-exempt goods). Vendors are Merchant of Record for goods VAT; the platform charges 14% VAT on its own commission and ad invoices. `PriceSnapshot` freezes `GrossAmount`, `DiscountAmount`, `NetAmount`, `TaxRate`, `TaxAmount`, and `CommissionRate` per line from R1. Live Egyptian Tax Authority (ETA) e-invoicing/e-receipt API integration is deferred to **Release 2** after legal/tax-counsel sign-off. |
| 5 | **Cash on Delivery (COD)** | **Prepaid-only in Release 1.** `Ordering` and `Payments` keep `PaymentMethod` extensible so COD (COD fee, courier cash-collection ledger account, per-buyer COD risk caps) slots in cleanly as an **R1.5 fast-follow** right after R1 launch without re-architecting the saga. |
| 6 | **R1 Shipping Pricing** | Configurable flat / Egypt-governorate-zone shipping fee per vendor in R1, excluded from commission base (`06-pricing-promotions-ads.md` §1). Live multi-courier rate shopping remains R3. |

## Consequences

- **Positive:** Eliminates multi-partial-capture failures and 7-day auth expirations on Egyptian rails; protects R1 launch date from COD/ETA delays while preserving exact tax/currency schema for R2/R3.
- **Trade-off:** Pre-shipment cancellations on capture-at-checkout rails trigger a provider refund rather than a free void (still fully handled by `Payments.RefundPayment` and `EscrowLiability` reversal).
- **Reversibility:** Changing a card acquirer from capture-at-checkout to auth-then-capture is a configuration flag inside `Payments.Infrastructure/Providers/` with zero domain changes.
