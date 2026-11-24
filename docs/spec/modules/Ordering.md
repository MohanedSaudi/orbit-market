# Module: Ordering

- Subdomain type: **core**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `ordering`
- Note: saga plus the order lifecycle
- Public API: `IOrderingApi` in `Orbit.Modules.Ordering.Contracts`

## Features, aggregates and use cases

### Carts
- Domain types: Cart, CartItem, CartErrors, ICartRepository
- Domain events: CartItemAdded, CartMerged
- Commands: AddCartItem, RemoveCartItem, ChangeCartItemQuantity, MergeCart, ExpireCarts
- Queries: GetCart

### Checkout
- Domain types: OrderGroup, CheckoutStep, CheckoutPolicy, CheckoutErrors, IOrderGroupRepository
- Domain events: CheckoutStarted, OrderGroupPlaced, OrderGroupRejected
- Commands: StartCheckout, AdvanceCheckout, CompensateCheckout
- Queries: GetCheckoutStatus

### Orders
- Domain types: SubOrder, OrderLine, SubOrderStatus, SubOrderErrors, ISubOrderRepository, Address, PriceSnapshot
- Domain events: OrderPlaced, OrderConfirmed, OrderPacked, OrderShipped, OrderDelivered, OrderCancelled, LineCancelled, OrderCompleted, ReturnWindowClosed
- Commands: ConfirmSubOrder, PackSubOrder, CancelOrder, CancelOrderLine, MarkShipped, MarkDelivered, CloseReturnWindow
- Queries: GetOrderById, ListBuyerOrders, ListVendorPickList, GetOrderTimeline

### Returns
- Domain types: ReturnRequest, ReturnReason, ReturnStatus, ReturnErrors, IReturnRequestRepository
- Domain events: ReturnRequested, ReturnApproved, ReturnRejected, ReturnCompleted
- Commands: RequestReturn, ApproveReturn, RejectReturn, CompleteReturn
- Queries: GetReturn, ListVendorReturns

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| SubOrder (Ordering) | Place, Confirm, Pack, Cancel, RequestReturn | OrderPlaced, OrderCancelled, ReturnRequested | Legal state transitions, one vendor, total equals lines, price snapshot immutable |
| OrderGroup (Ordering) | StartCheckout, Advance, Compensate | CheckoutStarted, OrderGroupPlaced | Each saga step runs once, compensations are idempotent |
| Cart (Ordering) | AddItem, Merge, Expire | CartItemAdded, CartMerged | Quantity limits, expiry |

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| StockReserved | Authorize payment | Ordering |
| PaymentAuthorized | Place sub-orders | Ordering |
| PaymentFailed or ReservationExpired | Release stock, revert coupon, cancel pending order | Ordering |
| ShipmentDelivered | Open the return window | Ordering |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `CheckoutStarted` | Buyer confirms | Reporting: funnel step |
| `OrderGroupPlaced` | Payment authorized, sub-orders created | Inventory: commit reservations<br>Pricing: confirm coupon redemption<br>Payments: link intent to order<br>Notifications: confirmations to buyer and vendors<br>Reporting: GMV and funnel |
| `OrderGroupRejected` | No stock or payment failure | Notifications: tell buyer<br>Reporting: funnel drop-off |
| `OrderConfirmed` | Vendor accepts | Fulfillment: prepare shipment booking<br>Notifications: tell buyer |
| `OrderPacked` | Vendor packs | Notifications: tell buyer |
| `OrderShipped` | Shipment created | Notifications: tracking link<br>Reporting: fulfilment time |
| `OrderDelivered` | Courier confirms | Reviews: allow a review<br>Notifications: ask for feedback<br>Reporting: delivery time |
| `OrderCancelled` | Buyer or vendor cancels | Payments: void or refund<br>Inventory: release stock<br>Pricing: revert coupon<br>Notifications: notify both<br>Reporting: cancellations |
| `LineCancelled` | One line cancelled | Payments: partial void or refund<br>Inventory: release those units<br>Vendors: cancellation score<br>Notifications: notify buyer |
| `ReturnRequested` | Buyer asks within the window | Notifications: tell vendor |
| `ReturnApproved` | Vendor approves | Fulfillment: create return shipment<br>Notifications: label to buyer |
| `ReturnRejected` | Vendor rejects | Notifications: tell buyer<br>Reporting: support queue |
| `ReturnCompleted` | Return received and accepted | Payments: refund and ledger reversal<br>Vendors: quality score<br>Reporting: return rate |
| `ReturnWindowClosed` | Hangfire job after 14 days | Payments: release escrow and charge commission |
| `OrderCompleted` | Window closed with no return | Vendors: completed count for tier<br>Reporting: completed GMV |

## Integration events consumed

- `ReservationExpired` (from Inventory — `ReserveStock` is called synchronously via `IInventoryApi`, so no async `StockReserved`/`StockReservationFailed` consumer is needed)
- `PaymentAuthorized` (from Payments — triggers auto-void if `OrderGroup` already expired)
- `PaymentFailed` (from Payments)
- `PaymentCaptured` (from Payments)
- `RefundIssued` (from Payments)
- `ShipmentCreated` (from Fulfillment)
- `ShipmentInTransit` (from Fulfillment)
- `ShipmentDelivered` (from Fulfillment)
- `DeliveryFailed` (from Fulfillment)
- `ReturnReceived` (from Fulfillment)
- `UserSuspended` (from Identity — `EmailVerified` is enforced synchronously via fresh JWT claim / cached `IIdentityApi`, not an eventual read copy)
- `UserDeletionRequested` / `UserAnonymized` (from Identity — anonymize shipping addresses after 30-day grace period)
- `VendorSuspended` (from Vendors)
- `ProductUnpublished` (from Catalog)
- `ProductChanged` (from Catalog)
- `PriceChanged` (from Pricing)
- `ChargebackOpened` (from Payments)

> **Security note (`AR-04`):** Internal saga and job commands (`AdvanceCheckout`, `CompensateCheckout`, `MarkShipped`, `MarkDelivered`, `CloseReturnWindow`, `ExpireCarts`) run via internal dispatcher/jobs/consumers — **never** exposed as public HTTP endpoints. `StartCheckout` returns `202 Accepted` with 3DS token (`ADR-0017`).

## User stories

- **US-PRC-04** [R2] As a vendor, I want a promo code giving 20% off with a maximum of 200 and a minimum basket of 500, so that I can run a campaign.
  - Given a basket of 400, when the buyer applies the code, then it is refused with the reason
  - Given a basket of 2000, when the buyer applies the code, then the discount is 200, not 400
- **US-INV-02** [R1] As the platform, I want unpaid reservations to expire after 10 minutes, so that stock returns to sale.
  - Given an unpaid reservation, when 10 minutes pass, then the stock is available again and the pending order is cancelled
- **US-CRT-01** [R1] As a guest, I want my cart kept when I sign in, so that I do not lose my selection.
  - Given a guest cart with 2 items, when I sign in, then the items merge with my saved cart and prices are refreshed
- **US-ORD-01** [R1] As a buyer, I want to pay for items from several vendors in one checkout, so that buying is simple.
  - Given a valid cart, when I confirm, then one order group with one sub-order per vendor exists, stock is reserved and payment is authorized
  - Given I double-click confirm, when both requests arrive, then only one order group exists
- **US-ORD-02** [R1] As a buyer, I want to cancel before packing, so that I am not charged for unwanted items.
  - Given a Confirmed order, when I cancel, then the authorization is voided, stock is released and I get a confirmation
  - Given a Shipped order, when I cancel, then I get 409 with a pointer to the return flow
- **US-ORD-03** [R1] As a vendor packer, I want a pick list of confirmed orders, so that I pack efficiently.
  - Given confirmed orders, when I open the pick list, then I see only my store’s lines, oldest first
- **US-ORD-04** [R2] As a vendor, I want to cancel one line for stock-out, so that the rest of the order still ships.
  - Given an order with 3 lines, when I cancel 1, then only that line is voided and the other two proceed
- **US-ORD-05** [R2] As a buyer, I want to return an item within 14 days of delivery, so that I get my money back for faulty goods.
  - Given a delivered order inside the window, when I request a return, then the vendor is notified
  - Given the window has closed, when I request a return, then I get ProblemDetails explaining the deadline
- **US-PAY-01** [R1] As a vendor, I want funds released after the return window, so that I am paid for delivered goods.
  - Given a delivered order, when the return window closes, then escrow is released, commission is charged and my balance is credited

## Expected files

```
Ordering/  # saga plus the order lifecycle
  Orbit.Modules.Ordering.Contracts/  # public surface: the only project other modules may reference
    IOrderingApi.cs  # synchronous public API
    Dtos/
      CartsDto.cs
      CheckoutDto.cs
      OrdersDto.cs
      ReturnsDto.cs
    IntegrationEvents/
      CheckoutStartedIntegrationEvent.cs
      OrderGroupPlacedIntegrationEvent.cs
      OrderGroupRejectedIntegrationEvent.cs
      OrderConfirmedIntegrationEvent.cs
      OrderPackedIntegrationEvent.cs
      OrderShippedIntegrationEvent.cs
      OrderDeliveredIntegrationEvent.cs
      OrderCancelledIntegrationEvent.cs
      LineCancelledIntegrationEvent.cs
      ReturnRequestedIntegrationEvent.cs
      ReturnApprovedIntegrationEvent.cs
      ReturnRejectedIntegrationEvent.cs
      ReturnCompletedIntegrationEvent.cs
      ReturnWindowClosedIntegrationEvent.cs
      OrderCompletedIntegrationEvent.cs
  Orbit.Modules.Ordering.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    Carts/
      Cart.cs
      CartItem.cs
      CartErrors.cs
      ICartRepository.cs
      Events/
        CartItemAddedDomainEvent.cs
        CartMergedDomainEvent.cs
    Checkout/
      OrderGroup.cs
      CheckoutStep.cs
      CheckoutPolicy.cs
      CheckoutErrors.cs
      IOrderGroupRepository.cs
      Events/
        CheckoutStartedDomainEvent.cs
        OrderGroupPlacedDomainEvent.cs
        OrderGroupRejectedDomainEvent.cs
    Orders/
      SubOrder.cs
      OrderLine.cs
      SubOrderStatus.cs
      SubOrderErrors.cs
      ISubOrderRepository.cs
      Address.cs
      PriceSnapshot.cs
      Events/
        OrderPlacedDomainEvent.cs
        OrderConfirmedDomainEvent.cs
        OrderPackedDomainEvent.cs
        OrderShippedDomainEvent.cs
        OrderDeliveredDomainEvent.cs
        OrderCancelledDomainEvent.cs
        LineCancelledDomainEvent.cs
        OrderCompletedDomainEvent.cs
        ReturnWindowClosedDomainEvent.cs
    Returns/
      ReturnRequest.cs
      ReturnReason.cs
      ReturnStatus.cs
      ReturnErrors.cs
      IReturnRequestRepository.cs
      Events/
        ReturnRequestedDomainEvent.cs
        ReturnApprovedDomainEvent.cs
        ReturnRejectedDomainEvent.cs
        ReturnCompletedDomainEvent.cs
  Orbit.Modules.Ordering.Application/  # use cases, one folder per use case
    PublicApi/
      OrderingApi.cs  # implements the Contracts interface
    Carts/
      AddCartItem/
        AddCartItemCommand.cs
        AddCartItemCommandHandler.cs
        AddCartItemCommandValidator.cs
      RemoveCartItem/
        RemoveCartItemCommand.cs
        RemoveCartItemCommandHandler.cs
        RemoveCartItemCommandValidator.cs
      ChangeCartItemQuantity/
        ChangeCartItemQuantityCommand.cs
        ChangeCartItemQuantityCommandHandler.cs
        ChangeCartItemQuantityCommandValidator.cs
      MergeCart/
        MergeCartCommand.cs
        MergeCartCommandHandler.cs
        MergeCartCommandValidator.cs
      ExpireCarts/
        ExpireCartsCommand.cs
        ExpireCartsCommandHandler.cs
        ExpireCartsCommandValidator.cs
      GetCart/
        GetCartQuery.cs
        GetCartQueryHandler.cs
        GetCartResponse.cs
      DomainEventHandlers/
        CartItemAddedDomainEventHandler.cs
        CartMergedDomainEventHandler.cs
    Checkout/
      StartCheckout/
        StartCheckoutCommand.cs
        StartCheckoutCommandHandler.cs
        StartCheckoutCommandValidator.cs
      AdvanceCheckout/
        AdvanceCheckoutCommand.cs
        AdvanceCheckoutCommandHandler.cs
        AdvanceCheckoutCommandValidator.cs
      CompensateCheckout/
        CompensateCheckoutCommand.cs
        CompensateCheckoutCommandHandler.cs
        CompensateCheckoutCommandValidator.cs
      GetCheckoutStatus/
        GetCheckoutStatusQuery.cs
        GetCheckoutStatusQueryHandler.cs
        GetCheckoutStatusResponse.cs
      DomainEventHandlers/
        CheckoutStartedDomainEventHandler.cs
        OrderGroupPlacedDomainEventHandler.cs
        OrderGroupRejectedDomainEventHandler.cs
    Orders/
      ConfirmSubOrder/
        ConfirmSubOrderCommand.cs
        ConfirmSubOrderCommandHandler.cs
        ConfirmSubOrderCommandValidator.cs
      PackSubOrder/
        PackSubOrderCommand.cs
        PackSubOrderCommandHandler.cs
        PackSubOrderCommandValidator.cs
      CancelOrder/
        CancelOrderCommand.cs
        CancelOrderCommandHandler.cs
        CancelOrderCommandValidator.cs
      CancelOrderLine/
        CancelOrderLineCommand.cs
        CancelOrderLineCommandHandler.cs
        CancelOrderLineCommandValidator.cs
      MarkShipped/
        MarkShippedCommand.cs
        MarkShippedCommandHandler.cs
        MarkShippedCommandValidator.cs
      MarkDelivered/
        MarkDeliveredCommand.cs
        MarkDeliveredCommandHandler.cs
        MarkDeliveredCommandValidator.cs
      CloseReturnWindow/
        CloseReturnWindowCommand.cs
        CloseReturnWindowCommandHandler.cs
        CloseReturnWindowCommandValidator.cs
      GetOrderById/
        GetOrderByIdQuery.cs
        GetOrderByIdQueryHandler.cs
        GetOrderByIdResponse.cs
      ListBuyerOrders/
        ListBuyerOrdersQuery.cs
        ListBuyerOrdersQueryHandler.cs
        ListBuyerOrdersResponse.cs
      ListVendorPickList/
        ListVendorPickListQuery.cs
        ListVendorPickListQueryHandler.cs
        ListVendorPickListResponse.cs
      GetOrderTimeline/
        GetOrderTimelineQuery.cs
        GetOrderTimelineQueryHandler.cs
        GetOrderTimelineResponse.cs
      DomainEventHandlers/
        OrderPlacedDomainEventHandler.cs
        OrderConfirmedDomainEventHandler.cs
        OrderPackedDomainEventHandler.cs
        OrderShippedDomainEventHandler.cs
        OrderDeliveredDomainEventHandler.cs
        OrderCancelledDomainEventHandler.cs
        LineCancelledDomainEventHandler.cs
        OrderCompletedDomainEventHandler.cs
        ReturnWindowClosedDomainEventHandler.cs
    Returns/
      RequestReturn/
        RequestReturnCommand.cs
        RequestReturnCommandHandler.cs
        RequestReturnCommandValidator.cs
      ApproveReturn/
        ApproveReturnCommand.cs
        ApproveReturnCommandHandler.cs
        ApproveReturnCommandValidator.cs
      RejectReturn/
        RejectReturnCommand.cs
        RejectReturnCommandHandler.cs
        RejectReturnCommandValidator.cs
      CompleteReturn/
        CompleteReturnCommand.cs
        CompleteReturnCommandHandler.cs
        CompleteReturnCommandValidator.cs
      GetReturn/
        GetReturnQuery.cs
        GetReturnQueryHandler.cs
        GetReturnResponse.cs
      ListVendorReturns/
        ListVendorReturnsQuery.cs
        ListVendorReturnsQueryHandler.cs
        ListVendorReturnsResponse.cs
      DomainEventHandlers/
        ReturnRequestedDomainEventHandler.cs
        ReturnApprovedDomainEventHandler.cs
        ReturnRejectedDomainEventHandler.cs
        ReturnCompletedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnStockReservedHandler.cs
      OnStockReservationFailedHandler.cs
      OnReservationExpiredHandler.cs
      OnPaymentAuthorizedHandler.cs
      OnPaymentFailedHandler.cs
      OnPaymentCapturedHandler.cs
      OnRefundIssuedHandler.cs
      OnShipmentCreatedHandler.cs
      OnShipmentInTransitHandler.cs
      OnShipmentDeliveredHandler.cs
      OnDeliveryFailedHandler.cs
      OnReturnReceivedHandler.cs
      OnEmailVerifiedHandler.cs
      OnUserSuspendedHandler.cs
      OnVendorSuspendedHandler.cs
      OnProductUnpublishedHandler.cs
      OnProductChangedHandler.cs
      OnPriceChangedHandler.cs
      OnChargebackOpenedHandler.cs
    Abstractions/
      IOrderingUnitOfWork.cs
  Orbit.Modules.Ordering.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      OrderingDbContext.cs  # schema: ordering
      OrderingDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    Carts/
      CartConfiguration.cs
      CartRepository.cs
    Checkout/
      OrderGroupConfiguration.cs
      OrderGroupRepository.cs
    Orders/
      SubOrderConfiguration.cs
      SubOrderRepository.cs
      OrderLineConfiguration.cs
    Returns/
      ReturnRequestConfiguration.cs
      ReturnRequestRepository.cs
    Messaging/
      OrderingConsumers.cs  # queue bindings
      OrderingOutboxConfiguration.cs
      OrderingInboxConfiguration.cs
    Gateways/  # call other modules through Contracts only
      InventoryGateway.cs
      PricingGateway.cs
      PaymentsGateway.cs
      VendorsGateway.cs
    Jobs/  # Hangfire
      CloseReturnWindowsJob.cs
      ExpireCartsJob.cs
    OrderingModule.cs  # DI registration
    OrderingOptions.cs
  Orbit.Modules.Ordering.Presentation/  # minimal API endpoints
    OrderingEndpoints.cs  # MapGroup and policies
    Carts/
      AddCartItemEndpoint.cs
      RemoveCartItemEndpoint.cs
      ChangeCartItemQuantityEndpoint.cs
      MergeCartEndpoint.cs
      ExpireCartsEndpoint.cs
      GetCartEndpoint.cs
      AddCartItemRequest.cs
      RemoveCartItemRequest.cs
      ChangeCartItemQuantityRequest.cs
      MergeCartRequest.cs
      ExpireCartsRequest.cs
    Checkout/
      StartCheckoutEndpoint.cs
      AdvanceCheckoutEndpoint.cs
      CompensateCheckoutEndpoint.cs
      GetCheckoutStatusEndpoint.cs
      StartCheckoutRequest.cs
      AdvanceCheckoutRequest.cs
      CompensateCheckoutRequest.cs
    Orders/
      ConfirmSubOrderEndpoint.cs
      PackSubOrderEndpoint.cs
      CancelOrderEndpoint.cs
      CancelOrderLineEndpoint.cs
      MarkShippedEndpoint.cs
      MarkDeliveredEndpoint.cs
      CloseReturnWindowEndpoint.cs
      GetOrderByIdEndpoint.cs
      ListBuyerOrdersEndpoint.cs
      ListVendorPickListEndpoint.cs
      GetOrderTimelineEndpoint.cs
      ConfirmSubOrderRequest.cs
      PackSubOrderRequest.cs
      CancelOrderRequest.cs
      CancelOrderLineRequest.cs
      MarkShippedRequest.cs
      MarkDeliveredRequest.cs
      CloseReturnWindowRequest.cs
    Returns/
      RequestReturnEndpoint.cs
      ApproveReturnEndpoint.cs
      RejectReturnEndpoint.cs
      CompleteReturnEndpoint.cs
      GetReturnEndpoint.cs
      ListVendorReturnsEndpoint.cs
      RequestReturnRequest.cs
      ApproveReturnRequest.cs
      RejectReturnRequest.cs
      CompleteReturnRequest.cs
```
