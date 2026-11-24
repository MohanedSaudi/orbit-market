# Module: Fulfillment

- Subdomain type: **supporting**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `fulfillment`
- Note: integration-heavy
- Public API: `IFulfillmentApi` in `Orbit.Modules.Fulfillment.Contracts`

## Features, aggregates and use cases

### Shipments
- Domain types: Shipment, ShipmentStatus, TrackingNumber, ShipmentErrors, IShipmentRepository
- Domain events: ShipmentCreated, ShipmentInTransit, ShipmentDelivered, DeliveryFailed, ReturnShipmentCreated, ReturnReceived
- Commands: CreateShipment, RecordTrackingUpdate, ConfirmDelivery, CreateReturnShipment, ReceiveReturn
- Queries: GetShipment, TrackShipment, ListVendorShipments

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| Shipment (Fulfillment) | Create, MarkInTransit, MarkDelivered | ShipmentCreated, ShipmentDelivered | Status only moves forward, events deduplicated by id |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `ShipmentCreated` | Vendor books courier | Payments: capture payment<br>Ordering: mark shipped<br>Notifications: tell buyer |
| `ShipmentInTransit` | Courier webhook | Ordering: update tracking |
| `ShipmentDelivered` | Courier webhook | Ordering: mark delivered and open the return window<br>Reviews: allow review |
| `DeliveryFailed` | Courier cannot deliver | Ordering: return-to-sender path<br>Payments: refund<br>Inventory: restock after inspection<br>Notifications: tell buyer |
| `ReturnShipmentCreated` | Return approved | Notifications: label to buyer |
| `ReturnReceived` | Warehouse scans parcel | Inventory: inspect and restock or mark damaged<br>Payments: refund<br>Ordering: complete the return |

## Integration events consumed

- `OrderConfirmed` (from Ordering — materializes a `PendingShipment` address/store snapshot only; courier booking occurs later on `CreateShipment`)
- `ReturnApproved` (from Ordering)

## User stories

- **US-ORD-05** [R2] As a buyer, I want to return an item within 14 days of delivery, so that I get my money back for faulty goods.
  - Given a delivered order inside the window, when I request a return, then the vendor is notified
  - Given the window has closed, when I request a return, then I get ProblemDetails explaining the deadline

## Expected files

```
Fulfillment/  # integration-heavy
  Orbit.Modules.Fulfillment.Contracts/  # public surface: the only project other modules may reference
    IFulfillmentApi.cs  # synchronous public API
    Dtos/
      ShipmentsDto.cs
    IntegrationEvents/
      ShipmentCreatedIntegrationEvent.cs
      ShipmentInTransitIntegrationEvent.cs
      ShipmentDeliveredIntegrationEvent.cs
      DeliveryFailedIntegrationEvent.cs
      ReturnShipmentCreatedIntegrationEvent.cs
      ReturnReceivedIntegrationEvent.cs
  Orbit.Modules.Fulfillment.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    Shipments/
      Shipment.cs
      ShipmentStatus.cs
      TrackingNumber.cs
      ShipmentErrors.cs
      IShipmentRepository.cs
      Events/
        ShipmentCreatedDomainEvent.cs
        ShipmentInTransitDomainEvent.cs
        ShipmentDeliveredDomainEvent.cs
        DeliveryFailedDomainEvent.cs
        ReturnShipmentCreatedDomainEvent.cs
        ReturnReceivedDomainEvent.cs
  Orbit.Modules.Fulfillment.Application/  # use cases, one folder per use case
    PublicApi/
      FulfillmentApi.cs  # implements the Contracts interface
    Shipments/
      CreateShipment/
        CreateShipmentCommand.cs
        CreateShipmentCommandHandler.cs
        CreateShipmentCommandValidator.cs
      RecordTrackingUpdate/
        RecordTrackingUpdateCommand.cs
        RecordTrackingUpdateCommandHandler.cs
        RecordTrackingUpdateCommandValidator.cs
      ConfirmDelivery/
        ConfirmDeliveryCommand.cs
        ConfirmDeliveryCommandHandler.cs
        ConfirmDeliveryCommandValidator.cs
      CreateReturnShipment/
        CreateReturnShipmentCommand.cs
        CreateReturnShipmentCommandHandler.cs
        CreateReturnShipmentCommandValidator.cs
      ReceiveReturn/
        ReceiveReturnCommand.cs
        ReceiveReturnCommandHandler.cs
        ReceiveReturnCommandValidator.cs
      GetShipment/
        GetShipmentQuery.cs
        GetShipmentQueryHandler.cs
        GetShipmentResponse.cs
      TrackShipment/
        TrackShipmentQuery.cs
        TrackShipmentQueryHandler.cs
        TrackShipmentResponse.cs
      ListVendorShipments/
        ListVendorShipmentsQuery.cs
        ListVendorShipmentsQueryHandler.cs
        ListVendorShipmentsResponse.cs
      DomainEventHandlers/
        ShipmentCreatedDomainEventHandler.cs
        ShipmentInTransitDomainEventHandler.cs
        ShipmentDeliveredDomainEventHandler.cs
        DeliveryFailedDomainEventHandler.cs
        ReturnShipmentCreatedDomainEventHandler.cs
        ReturnReceivedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnOrderConfirmedHandler.cs
      OnReturnApprovedHandler.cs
    Abstractions/
      IFulfillmentUnitOfWork.cs
  Orbit.Modules.Fulfillment.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      FulfillmentDbContext.cs  # schema: fulfillment
      FulfillmentDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    Shipments/
      ShipmentConfiguration.cs
      ShipmentRepository.cs
    Messaging/
      FulfillmentConsumers.cs  # queue bindings
      FulfillmentOutboxConfiguration.cs
      FulfillmentInboxConfiguration.cs
    Couriers/  # anti-corruption layer
      ICourierGateway.cs
      CourierGatewayFactory.cs
      ExampleCourierGateway.cs
      CourierWebhookVerifier.cs
      LabelPrinter.cs
    FulfillmentModule.cs  # DI registration
    FulfillmentOptions.cs
  Orbit.Modules.Fulfillment.Presentation/  # minimal API endpoints
    FulfillmentEndpoints.cs  # MapGroup and policies
    Shipments/
      CreateShipmentEndpoint.cs
      RecordTrackingUpdateEndpoint.cs
      ConfirmDeliveryEndpoint.cs
      CreateReturnShipmentEndpoint.cs
      ReceiveReturnEndpoint.cs
      GetShipmentEndpoint.cs
      TrackShipmentEndpoint.cs
      ListVendorShipmentsEndpoint.cs
      CreateShipmentRequest.cs
      RecordTrackingUpdateRequest.cs
      ConfirmDeliveryRequest.cs
      CreateReturnShipmentRequest.cs
      ReceiveReturnRequest.cs
    Webhooks/
      CourierWebhookEndpoint.cs
```
