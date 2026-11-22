# Stories: Pricing

## US-PRC-05 [R2] As the platform, I want clear stacking rules, so that discounts never combine in surprising ways.

Modules: Pricing

- Given an exclusive promotion and a stackable one, when both match a line, then the best exclusive plus the stackable apply
- Given a flash-sale item and a coupon, when the buyer applies the coupon, then the coupon is refused for that item

Tasks:
- PRI-019 Pricing: PriceCart domain behavior and unit tests (STRONG, S12, R1)
- PRI-020 Pricing: PriceCart command, handler, validator (STRONG, S12, R1)
- PRI-021 Pricing: PriceCart endpoint, request and integration test (STANDARD, S12, R1)

## US-PRC-06 [R2] As a vendor, I want returns to refund the exact discounted amount, so that accounting stays correct.

Modules: Pricing, Payments

- Given an order with a coupon, when one line is returned, then the refund equals that line’s allocated net amount and commission is reversed proportionally

Tasks:
- PAY-015 Payments: RefundPayment domain behavior and unit tests (STRONG, S14, R1)
- PAY-016 Payments: RefundPayment command, handler, validator (STRONG, S14, R1)
- PAY-017 Payments: RefundPayment endpoint, request and integration test (STANDARD, S14, R1)

