# Module: Inventory

- Subdomain type: **core**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `inventory`
- Note: atomic conditional updates, TTL reservations
- Public API: `IInventoryApi` in `Orbit.Modules.Inventory.Contracts`

## Features, aggregates and use cases

### StockItems
- Domain types: StockItem, Warehouse, StockAdjustment, AdjustmentReason, StockErrors, IStockItemRepository
- Domain events: StockAdjusted, StockLow
- Commands: AdjustStock, CreateStockItems
- Queries: GetStock, ListLowStock

### Reservations
- Domain types: Reservation, ReservationLine, ReservationStatus, ReservationPolicy, IReservationRepository
- Domain events: StockReserved, StockReservationFailed, ReservationCommitted, ReservationReleased, ReservationExpired
- Commands: ReserveStock, CommitReservation, ReleaseReservation, ExpireReservations
- Queries: GetReservation

### Returns
- Domain types: InspectionResult, ItemCondition
- Domain events: ItemRestocked, ItemMarkedDamaged
- Commands: InspectReturnedItem
- Queries: GetDamagedStock

### FlashSales
- Domain types: FlashSaleBucket, PurchaseLimit, FlashSaleRule
- Domain events: FlashSaleConfigured
- Commands: ConfigureFlashSale
- Queries: GetFlashSale

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| StockItem and Reservation (Inventory) | Reserve, Commit, Release, Adjust, Restock | StockReserved, ReservationExpired, ItemRestocked | Available never below zero, reservation has a TTL |

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| ProductPublished | Create stock items and price entries, update counters | Inventory, Pricing, Reporting |
| OrderCancelled | Void or refund, release stock, revert coupon, notify | Payments, Inventory, Pricing, Notifications |
| ReturnReceived | Inspect stock, issue refund | Inventory, Payments |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `StockAdjusted` | Vendor or system adjusts stock | Catalog: update availability on the listing<br>Reporting: stock movements |
| `StockReserved` | Reservation accepted | Ordering: continue the saga and authorize payment |
| `StockReservationFailed` | Not enough stock | Ordering: reject the order group and tell the buyer |
| `ReservationCommitted` | Order placed | Reporting: reserved to sold |
| `ReservationReleased` | Cancel or payment failure | Catalog: refresh availability |
| `ReservationExpired` | TTL passed (Hangfire job) | Ordering: cancel the pending order group<br>Payments: void any authorization |
| `StockLow` | Below threshold | Notifications: alert vendor<br>Reporting: low stock list |
| `ItemRestocked` | Returned item in good condition | Catalog: refresh availability<br>Reporting: returns report |
| `ItemMarkedDamaged` | Returned item damaged | Vendors: record quality issue<br>Payments: open vendor claim if vendor fault<br>Reporting: write-offs |

## Integration events consumed

- `ProductPublished` (from Catalog)
- `ProductUnpublished` (from Catalog)
- `OrderGroupPlaced` (from Ordering)
- `OrderCancelled` (from Ordering)
- `LineCancelled` (from Ordering)
- `ReturnReceived` (from Fulfillment)
- `DeliveryFailed` (from Fulfillment)

> **Security note (`AR-04`):** Internal commands (`CreateStockItems`, `ReserveStock`, `CommitReservation`, `ReleaseReservation`, `ExpireReservations`) run via `IInventoryApi`, Hangfire jobs, or consumers — **never** exposed as public HTTP endpoints. Multi-SKU reservations lock/update SKUs in deterministic `SkuId ASC` order to prevent deadlocks. Sharded `FlashSaleBucket` ships in R2 (`ADR-0018`).

## User stories

- **US-INV-01** [R1] As a vendor, I want stock never to go negative, so that I never cancel for stock-outs.
  - Given 1 unit left, when 100 buyers check out at once, then exactly one reservation succeeds and 99 receive out-of-stock
- **US-INV-02** [R1] As the platform, I want unpaid reservations to expire after 10 minutes, so that stock returns to sale.
  - Given an unpaid reservation, when 10 minutes pass, then the stock is available again and the pending order is cancelled
- **US-INV-03** [R2] As the platform, I want a per-buyer limit during flash sales, so that one buyer cannot take all the stock.
  - Given a limit of 2 per buyer, when I try to reserve 3, then I get a limit error and nothing is reserved
- **US-ORD-01** [R1] As a buyer, I want to pay for items from several vendors in one checkout, so that buying is simple.
  - Given a valid cart, when I confirm, then one order group with one sub-order per vendor exists, stock is reserved and payment is authorized
  - Given I double-click confirm, when both requests arrive, then only one order group exists
- **US-ORD-02** [R1] As a buyer, I want to cancel before packing, so that I am not charged for unwanted items.
  - Given a Confirmed order, when I cancel, then the authorization is voided, stock is released and I get a confirmation
  - Given a Shipped order, when I cancel, then I get 409 with a pointer to the return flow

## Expected files

```
Inventory/  # atomic conditional updates, TTL reservations
  Orbit.Modules.Inventory.Contracts/  # public surface: the only project other modules may reference
    IInventoryApi.cs  # synchronous public API
    Dtos/
      StockItemsDto.cs
      ReservationsDto.cs
      ReturnsDto.cs
      FlashSalesDto.cs
    IntegrationEvents/
      StockAdjustedIntegrationEvent.cs
      StockReservedIntegrationEvent.cs
      StockReservationFailedIntegrationEvent.cs
      ReservationCommittedIntegrationEvent.cs
      ReservationReleasedIntegrationEvent.cs
      ReservationExpiredIntegrationEvent.cs
      StockLowIntegrationEvent.cs
      ItemRestockedIntegrationEvent.cs
      ItemMarkedDamagedIntegrationEvent.cs
  Orbit.Modules.Inventory.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    StockItems/
      StockItem.cs
      Warehouse.cs
      StockAdjustment.cs
      AdjustmentReason.cs
      StockErrors.cs
      IStockItemRepository.cs
      Events/
        StockAdjustedDomainEvent.cs
        StockLowDomainEvent.cs
    Reservations/
      Reservation.cs
      ReservationLine.cs
      ReservationStatus.cs
      ReservationPolicy.cs
      IReservationRepository.cs
      Events/
        StockReservedDomainEvent.cs
        StockReservationFailedDomainEvent.cs
        ReservationCommittedDomainEvent.cs
        ReservationReleasedDomainEvent.cs
        ReservationExpiredDomainEvent.cs
    Returns/
      InspectionResult.cs
      ItemCondition.cs
      Events/
        ItemRestockedDomainEvent.cs
        ItemMarkedDamagedDomainEvent.cs
    FlashSales/
      FlashSaleBucket.cs
      PurchaseLimit.cs
      FlashSaleRule.cs
      Events/
        FlashSaleConfiguredDomainEvent.cs
  Orbit.Modules.Inventory.Application/  # use cases, one folder per use case
    PublicApi/
      InventoryApi.cs  # implements the Contracts interface
    StockItems/
      AdjustStock/
        AdjustStockCommand.cs
        AdjustStockCommandHandler.cs
        AdjustStockCommandValidator.cs
      CreateStockItems/
        CreateStockItemsCommand.cs
        CreateStockItemsCommandHandler.cs
        CreateStockItemsCommandValidator.cs
      GetStock/
        GetStockQuery.cs
        GetStockQueryHandler.cs
        GetStockResponse.cs
      ListLowStock/
        ListLowStockQuery.cs
        ListLowStockQueryHandler.cs
        ListLowStockResponse.cs
      DomainEventHandlers/
        StockAdjustedDomainEventHandler.cs
        StockLowDomainEventHandler.cs
    Reservations/
      ReserveStock/
        ReserveStockCommand.cs
        ReserveStockCommandHandler.cs
        ReserveStockCommandValidator.cs
      CommitReservation/
        CommitReservationCommand.cs
        CommitReservationCommandHandler.cs
        CommitReservationCommandValidator.cs
      ReleaseReservation/
        ReleaseReservationCommand.cs
        ReleaseReservationCommandHandler.cs
        ReleaseReservationCommandValidator.cs
      ExpireReservations/
        ExpireReservationsCommand.cs
        ExpireReservationsCommandHandler.cs
        ExpireReservationsCommandValidator.cs
      GetReservation/
        GetReservationQuery.cs
        GetReservationQueryHandler.cs
        GetReservationResponse.cs
      DomainEventHandlers/
        StockReservedDomainEventHandler.cs
        StockReservationFailedDomainEventHandler.cs
        ReservationCommittedDomainEventHandler.cs
        ReservationReleasedDomainEventHandler.cs
        ReservationExpiredDomainEventHandler.cs
    Returns/
      InspectReturnedItem/
        InspectReturnedItemCommand.cs
        InspectReturnedItemCommandHandler.cs
        InspectReturnedItemCommandValidator.cs
      GetDamagedStock/
        GetDamagedStockQuery.cs
        GetDamagedStockQueryHandler.cs
        GetDamagedStockResponse.cs
      DomainEventHandlers/
        ItemRestockedDomainEventHandler.cs
        ItemMarkedDamagedDomainEventHandler.cs
    FlashSales/
      ConfigureFlashSale/
        ConfigureFlashSaleCommand.cs
        ConfigureFlashSaleCommandHandler.cs
        ConfigureFlashSaleCommandValidator.cs
      GetFlashSale/
        GetFlashSaleQuery.cs
        GetFlashSaleQueryHandler.cs
        GetFlashSaleResponse.cs
      DomainEventHandlers/
        FlashSaleConfiguredDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnProductPublishedHandler.cs
      OnProductUnpublishedHandler.cs
      OnOrderGroupPlacedHandler.cs
      OnOrderCancelledHandler.cs
      OnLineCancelledHandler.cs
      OnReturnReceivedHandler.cs
      OnDeliveryFailedHandler.cs
    Abstractions/
      IInventoryUnitOfWork.cs
  Orbit.Modules.Inventory.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      InventoryDbContext.cs  # schema: inventory
      InventoryDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    StockItems/
      StockItemConfiguration.cs
      StockItemRepository.cs
      AtomicStockUpdater.cs
    Reservations/
      ReservationConfiguration.cs
      ReservationRepository.cs
    Returns/
      DamagedStockConfiguration.cs
    FlashSales/
      FlashSaleBucketConfiguration.cs
      BucketAllocator.cs
    Messaging/
      InventoryConsumers.cs  # queue bindings
      InventoryOutboxConfiguration.cs
      InventoryInboxConfiguration.cs
    Jobs/  # Hangfire
      ExpireReservationsJob.cs  # FOR UPDATE SKIP LOCKED batches
    InventoryModule.cs  # DI registration
    InventoryOptions.cs
  Orbit.Modules.Inventory.Presentation/  # minimal API endpoints
    InventoryEndpoints.cs  # MapGroup and policies
    StockItems/
      AdjustStockEndpoint.cs
      CreateStockItemsEndpoint.cs
      GetStockEndpoint.cs
      ListLowStockEndpoint.cs
      AdjustStockRequest.cs
      CreateStockItemsRequest.cs
    Reservations/
      ReserveStockEndpoint.cs
      CommitReservationEndpoint.cs
      ReleaseReservationEndpoint.cs
      ExpireReservationsEndpoint.cs
      GetReservationEndpoint.cs
      ReserveStockRequest.cs
      CommitReservationRequest.cs
      ReleaseReservationRequest.cs
      ExpireReservationsRequest.cs
    Returns/
      InspectReturnedItemEndpoint.cs
      GetDamagedStockEndpoint.cs
      InspectReturnedItemRequest.cs
    FlashSales/
      ConfigureFlashSaleEndpoint.cs
      GetFlashSaleEndpoint.cs
      ConfigureFlashSaleRequest.cs
```
