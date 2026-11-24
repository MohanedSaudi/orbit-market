# Module: Pricing

- Subdomain type: **core**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `pricing`
- Note: rule engine with specifications and strategies
- Public API: `IPricingApi` in `Orbit.Modules.Pricing.Contracts`

## Features, aggregates and use cases

### PriceLists
- Domain types: PriceList, PriceEntry, PriceErrors, IPriceListRepository, DateRange
- Domain events: PriceChanged
- Commands: SetPrice, SchedulePriceChange
- Queries: GetCartPrice, GetSkuPrice

### Coupons
- Domain types: Coupon, CouponRedemption, CouponCap, CouponErrors, ICouponRepository
- Domain events: CouponRedeemed, CouponRedemptionReverted, CouponExhausted
- Commands: CreateCoupon, RedeemCoupon, RevertCouponRedemption
- Queries: GetCoupon

### Promotions
- Domain types: Promotion, PromotionRule, StackingPolicy, PromotionBudget, IPromotionRepository
- Domain events: PromotionActivated, PromotionExpired
- Commands: CreatePromotion, ActivatePromotion, ExpirePromotions
- Queries: ListActivePromotions

### Engine
- Domain types: PricingEngine, PriceSnapshot
- Domain events: CartPriced
- Commands: PriceCart
- Queries: PreviewPrice

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| Coupon and Promotion (Pricing) | Create, Redeem, Revert | CouponRedeemed | Global cap and per-user limit never exceeded |

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| ProductPublished | Create stock items and price entries, update counters | Inventory, Pricing, Reporting |
| OrderCancelled | Void or refund, release stock, revert coupon, notify | Payments, Inventory, Pricing, Notifications |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `PriceChanged` | Price list updated | Catalog: update display price<br>Ordering: carts show the new price at next revalidation |
| `CouponRedeemed` | Redemption accepted | Reporting: campaign spend |
| `CouponRedemptionReverted` | Order cancelled or payment failed | Reporting: campaign spend corrected |
| `CouponExhausted` | Cap reached | Notifications: alert campaign owner |
| `PromotionExpired` | End date reached | Catalog: remove promotion badge<br>Reporting: close campaign |

## Integration events consumed

- `ProductPublished` (from Catalog)
- `OrderCancelled` (from Ordering)
- `OrderGroupRejected` (from Ordering)
- `PaymentFailed` (from Payments)
- `OrderGroupPlaced` (from Ordering)

## User stories

- **US-PRC-02** [R2] As a vendor, I want a buy one get one free promotion, so that I can clear stock.
  - Given 2 identical items in the cart, when the promotion applies, then I pay for one and the discount is allocated to the cheaper line
  - Given 4 items, when the promotion applies, then 2 are free (it repeats per group)
- **US-PRC-03** [R2] As a vendor, I want the second item at 50% off, so that buyers add more to the cart.
  - Given 2 shirts at 500, when the promotion applies, then the total is 750
- **US-PRC-04** [R2] As a vendor, I want a promo code giving 20% off with a maximum of 200 and a minimum basket of 500, so that I can run a campaign.
  - Given a basket of 400, when the buyer applies the code, then it is refused with the reason
  - Given a basket of 2000, when the buyer applies the code, then the discount is 200, not 400
- **US-PRC-05** [R2] As the platform, I want clear stacking rules, so that discounts never combine in surprising ways.
  - Given an exclusive promotion and a stackable one, when both match a line, then the best exclusive plus the stackable apply
  - Given a flash-sale item and a coupon, when the buyer applies the coupon, then the coupon is refused for that item
- **US-PRC-06** [R2] As a vendor, I want returns to refund the exact discounted amount, so that accounting stays correct.
  - Given an order with a coupon, when one line is returned, then the refund equals that line’s allocated net amount and commission is reversed proportionally
- **US-ORD-01** [R1] As a buyer, I want to pay for items from several vendors in one checkout, so that buying is simple.
  - Given a valid cart, when I confirm, then one order group with one sub-order per vendor exists, stock is reserved and payment is authorized
  - Given I double-click confirm, when both requests arrive, then only one order group exists
- **US-PRC-01** [R2] As an admin, I want a coupon with a global cap, so that campaign cost is bounded.
  - Given a cap of 1,000, when 2,000 buyers redeem at once, then exactly 1,000 succeed and the rest see exhausted

## Expected files

```
Pricing/  # rule engine with specifications and strategies
  Orbit.Modules.Pricing.Contracts/  # public surface: the only project other modules may reference
    IPricingApi.cs  # synchronous public API
    Dtos/
      PriceListsDto.cs
      CouponsDto.cs
      PromotionsDto.cs
      EngineDto.cs
    IntegrationEvents/
      PriceChangedIntegrationEvent.cs
      CouponRedeemedIntegrationEvent.cs
      CouponRedemptionRevertedIntegrationEvent.cs
      CouponExhaustedIntegrationEvent.cs
      PromotionExpiredIntegrationEvent.cs
  Orbit.Modules.Pricing.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    PriceLists/
      PriceList.cs
      PriceEntry.cs
      PriceErrors.cs
      IPriceListRepository.cs
      DateRange.cs
      Events/
        PriceChangedDomainEvent.cs
    Coupons/
      Coupon.cs
      CouponRedemption.cs
      CouponCap.cs
      CouponErrors.cs
      ICouponRepository.cs
      Events/
        CouponRedeemedDomainEvent.cs
        CouponRedemptionRevertedDomainEvent.cs
        CouponExhaustedDomainEvent.cs
    Promotions/
      Promotion.cs
      PromotionRule.cs
      StackingPolicy.cs
      PromotionBudget.cs
      IPromotionRepository.cs
      Events/
        PromotionActivatedDomainEvent.cs
        PromotionExpiredDomainEvent.cs
    Engine/
      PricingEngine.cs
      PriceSnapshot.cs
      Specifications/  # pure domain rules (never in Infrastructure)
        MinimumBasketSpecification.cs
        CategorySpecification.cs
        UserSegmentSpecification.cs
        DateWindowSpecification.cs
      Discounts/  # strategy pattern (pure domain rules)
        PercentageDiscount.cs
        FixedDiscount.cs
        BuyXGetYDiscount.cs
        TieredDiscount.cs
      Events/
        CartPricedDomainEvent.cs
  Orbit.Modules.Pricing.Application/  # use cases, one folder per use case
    PublicApi/
      PricingApi.cs  # implements the Contracts interface
    PriceLists/
      SetPrice/
        SetPriceCommand.cs
        SetPriceCommandHandler.cs
        SetPriceCommandValidator.cs
      SchedulePriceChange/
        SchedulePriceChangeCommand.cs
        SchedulePriceChangeCommandHandler.cs
        SchedulePriceChangeCommandValidator.cs
      GetCartPrice/
        GetCartPriceQuery.cs
        GetCartPriceQueryHandler.cs
        GetCartPriceResponse.cs
      GetSkuPrice/
        GetSkuPriceQuery.cs
        GetSkuPriceQueryHandler.cs
        GetSkuPriceResponse.cs
      DomainEventHandlers/
        PriceChangedDomainEventHandler.cs
    Coupons/
      CreateCoupon/
        CreateCouponCommand.cs
        CreateCouponCommandHandler.cs
        CreateCouponCommandValidator.cs
      RedeemCoupon/
        RedeemCouponCommand.cs
        RedeemCouponCommandHandler.cs
        RedeemCouponCommandValidator.cs
      RevertCouponRedemption/
        RevertCouponRedemptionCommand.cs
        RevertCouponRedemptionCommandHandler.cs
        RevertCouponRedemptionCommandValidator.cs
      GetCoupon/
        GetCouponQuery.cs
        GetCouponQueryHandler.cs
        GetCouponResponse.cs
      DomainEventHandlers/
        CouponRedeemedDomainEventHandler.cs
        CouponRedemptionRevertedDomainEventHandler.cs
        CouponExhaustedDomainEventHandler.cs
    Promotions/
      CreatePromotion/
        CreatePromotionCommand.cs
        CreatePromotionCommandHandler.cs
        CreatePromotionCommandValidator.cs
      ActivatePromotion/
        ActivatePromotionCommand.cs
        ActivatePromotionCommandHandler.cs
        ActivatePromotionCommandValidator.cs
      ExpirePromotions/
        ExpirePromotionsCommand.cs
        ExpirePromotionsCommandHandler.cs
        ExpirePromotionsCommandValidator.cs
      ListActivePromotions/
        ListActivePromotionsQuery.cs
        ListActivePromotionsQueryHandler.cs
        ListActivePromotionsResponse.cs
      DomainEventHandlers/
        PromotionActivatedDomainEventHandler.cs
        PromotionExpiredDomainEventHandler.cs
    Engine/
      PriceCart/
        PriceCartCommand.cs
        PriceCartCommandHandler.cs
        PriceCartCommandValidator.cs
      PreviewPrice/
        PreviewPriceQuery.cs
        PreviewPriceQueryHandler.cs
        PreviewPriceResponse.cs
      DomainEventHandlers/
        CartPricedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnProductPublishedHandler.cs
      OnOrderCancelledHandler.cs
      OnOrderGroupRejectedHandler.cs
      OnPaymentFailedHandler.cs
      OnOrderGroupPlacedHandler.cs
    Abstractions/
      IPricingUnitOfWork.cs
  Orbit.Modules.Pricing.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      PricingDbContext.cs  # schema: pricing
      PricingDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    PriceLists/
      PriceListConfiguration.cs
      PriceListRepository.cs
    Coupons/
      CouponConfiguration.cs
      CouponRepository.cs
      AtomicCouponCounter.cs
    Promotions/
      PromotionConfiguration.cs
      PromotionRepository.cs
    Engine/
    Messaging/
      PricingConsumers.cs  # queue bindings
      PricingOutboxConfiguration.cs
      PricingInboxConfiguration.cs
    PricingModule.cs  # DI registration
    PricingOptions.cs
  Orbit.Modules.Pricing.Presentation/  # minimal API endpoints
    PricingEndpoints.cs  # MapGroup and policies
    PriceLists/
      SetPriceEndpoint.cs
      SchedulePriceChangeEndpoint.cs
      GetCartPriceEndpoint.cs
      GetSkuPriceEndpoint.cs
      SetPriceRequest.cs
      SchedulePriceChangeRequest.cs
    Coupons/
      CreateCouponEndpoint.cs
      RedeemCouponEndpoint.cs
      RevertCouponRedemptionEndpoint.cs
      GetCouponEndpoint.cs
      CreateCouponRequest.cs
      RedeemCouponRequest.cs
      RevertCouponRedemptionRequest.cs
    Promotions/
      CreatePromotionEndpoint.cs
      ActivatePromotionEndpoint.cs
      ExpirePromotionsEndpoint.cs
      ListActivePromotionsEndpoint.cs
      CreatePromotionRequest.cs
      ActivatePromotionRequest.cs
      ExpirePromotionsRequest.cs
    Engine/
      PriceCartEndpoint.cs
      PreviewPriceEndpoint.cs
      PriceCartRequest.cs
```
