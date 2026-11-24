# Module: Catalog

- Subdomain type: **supporting**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `catalog`
- Note: search and listings are the heavy read side
- Public API: `ICatalogApi` in `Orbit.Modules.Catalog.Contracts`

## Features, aggregates and use cases

### Categories
- Domain types: Category, AttributeTemplate, AttributeDefinition, ICategoryRepository
- Domain events: CategoryCreated
- Commands: CreateCategory, UpdateAttributeTemplate
- Queries: GetCategoryTree

### Products
- Domain types: Product, Variant, ProductStatus, ProductMedia, LocalizedText, ProductErrors, IProductRepository
- Domain events: ProductSubmitted, ProductRejected, ProductPublished, ProductUnpublished, ProductChanged
- Commands: CreateProductDraft, UpdateProduct, SubmitProduct, ApproveProduct, RejectProduct, UnpublishProduct, ImportProductsCsv
- Queries: GetProduct, SearchListings, GetListingDetails, ListVendorProducts

### StoreCopies
- Domain types: StoreSummary
- Domain events: StoreSummaryRefreshed
- Commands: RefreshStoreSummary
- Queries: GetStoreSummary

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| Product (Catalog) | Draft, Submit, Approve, Unpublish | ProductPublished | Mandatory attributes complete before submit |

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| VendorSuspended | Hide listings, block payouts | Catalog, Payments |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `ProductSubmitted` | Vendor submits for moderation | Notifications: alert moderators |
| `ProductRejected` | Moderator rejects | Notifications: tell vendor with reason |
| `ProductPublished` | Moderator approves | Inventory: create zero stock items<br>Pricing: create price entries<br>Reporting: counters |
| `ProductUnpublished` | Vendor, admin or suspension | Inventory: block new reservations<br>Ordering: flag item unavailable in carts<br>Reporting: counters |
| `ProductChanged` | Content or attributes edited | Ordering: refresh title in carts (never in placed orders)<br>Catalog: invalidate cache tags |

## Integration events consumed

- `VendorApproved` (from Vendors)
- `VendorSuspended` (from Vendors)
- `VendorReinstated` (from Vendors)
- `VendorProfileChanged` (from Vendors)
- `StockAdjusted` (from Inventory)
- `ReservationReleased` (from Inventory)
- `ItemRestocked` (from Inventory)
- `PriceChanged` (from Pricing)
- `PromotionExpired` (from Pricing)
- `PromotionBudgetExhausted` (from Pricing, R2)
- `ReviewPublished` (from Reviews, R2)
- `CampaignActivated` (from Ads, R2)
- `PlacementBooked` / `PlacementExpired` (from Ads, R2 — banner scheduling)

> **R1/R2 notes:** Arabic search uses custom immutable Arabic normalizer + `pg_trgm` GIN indexes (`ADR-015`). R1 media uploads use MIME/size validation + server-side image re-encoding behind `IMediaScanner` (`ADR-0018`). In R2, `Catalog` calls `IAdsApi.GetSponsoredSlots` via Polly timeout/circuit breaker.

## User stories

- **US-ADS-02** [R2] As a vendor, I want a pay-per-click campaign with a bid and a daily budget, so that I control spend.
  - Given a running campaign, when a shopper clicks a sponsored result, then I am charged the second-price amount
- **US-CAT-01** [R1] As a catalog manager, I want to create a product with variants and publish it after moderation, so that buyers can find it.
  - Given a draft missing mandatory attributes, when I submit, then I get ProblemDetails listing each violation
  - Given an approved product, when it is published, then listing, stock and price entries are created by events
- **US-CAT-02** [R1] As a buyer, I want to filter by category, price, brand and rating, so that I find items quickly.
  - Given a large catalog, when I apply filters, then the first page returns in under 150 ms at p95 with keyset pagination

## Expected files

```
Catalog/  # search and listings are the heavy read side
  Orbit.Modules.Catalog.Contracts/  # public surface: the only project other modules may reference
    ICatalogApi.cs  # synchronous public API
    Dtos/
      CategoriesDto.cs
      ProductsDto.cs
      StoreCopiesDto.cs
    IntegrationEvents/
      ProductSubmittedIntegrationEvent.cs
      ProductRejectedIntegrationEvent.cs
      ProductPublishedIntegrationEvent.cs
      ProductUnpublishedIntegrationEvent.cs
      ProductChangedIntegrationEvent.cs
  Orbit.Modules.Catalog.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    Categories/
      Category.cs
      AttributeTemplate.cs
      AttributeDefinition.cs
      ICategoryRepository.cs
      Events/
        CategoryCreatedDomainEvent.cs
    Products/
      Product.cs
      Variant.cs
      ProductStatus.cs
      ProductMedia.cs
      LocalizedText.cs
      ProductErrors.cs
      IProductRepository.cs
      Events/
        ProductSubmittedDomainEvent.cs
        ProductRejectedDomainEvent.cs
        ProductPublishedDomainEvent.cs
        ProductUnpublishedDomainEvent.cs
        ProductChangedDomainEvent.cs
    StoreCopies/
      StoreSummary.cs
      Events/
        StoreSummaryRefreshedDomainEvent.cs
  Orbit.Modules.Catalog.Application/  # use cases, one folder per use case
    PublicApi/
      CatalogApi.cs  # implements the Contracts interface
    Categories/
      CreateCategory/
        CreateCategoryCommand.cs
        CreateCategoryCommandHandler.cs
        CreateCategoryCommandValidator.cs
      UpdateAttributeTemplate/
        UpdateAttributeTemplateCommand.cs
        UpdateAttributeTemplateCommandHandler.cs
        UpdateAttributeTemplateCommandValidator.cs
      GetCategoryTree/
        GetCategoryTreeQuery.cs
        GetCategoryTreeQueryHandler.cs
        GetCategoryTreeResponse.cs
      DomainEventHandlers/
        CategoryCreatedDomainEventHandler.cs
    Products/
      CreateProductDraft/
        CreateProductDraftCommand.cs
        CreateProductDraftCommandHandler.cs
        CreateProductDraftCommandValidator.cs
      UpdateProduct/
        UpdateProductCommand.cs
        UpdateProductCommandHandler.cs
        UpdateProductCommandValidator.cs
      SubmitProduct/
        SubmitProductCommand.cs
        SubmitProductCommandHandler.cs
        SubmitProductCommandValidator.cs
      ApproveProduct/
        ApproveProductCommand.cs
        ApproveProductCommandHandler.cs
        ApproveProductCommandValidator.cs
      RejectProduct/
        RejectProductCommand.cs
        RejectProductCommandHandler.cs
        RejectProductCommandValidator.cs
      UnpublishProduct/
        UnpublishProductCommand.cs
        UnpublishProductCommandHandler.cs
        UnpublishProductCommandValidator.cs
      ImportProductsCsv/
        ImportProductsCsvCommand.cs
        ImportProductsCsvCommandHandler.cs
        ImportProductsCsvCommandValidator.cs
      GetProduct/
        GetProductQuery.cs
        GetProductQueryHandler.cs
        GetProductResponse.cs
      SearchListings/
        SearchListingsQuery.cs
        SearchListingsQueryHandler.cs
        SearchListingsResponse.cs
      GetListingDetails/
        GetListingDetailsQuery.cs
        GetListingDetailsQueryHandler.cs
        GetListingDetailsResponse.cs
      ListVendorProducts/
        ListVendorProductsQuery.cs
        ListVendorProductsQueryHandler.cs
        ListVendorProductsResponse.cs
      DomainEventHandlers/
        ProductSubmittedDomainEventHandler.cs
        ProductRejectedDomainEventHandler.cs
        ProductPublishedDomainEventHandler.cs
        ProductUnpublishedDomainEventHandler.cs
        ProductChangedDomainEventHandler.cs
    StoreCopies/
      RefreshStoreSummary/
        RefreshStoreSummaryCommand.cs
        RefreshStoreSummaryCommandHandler.cs
        RefreshStoreSummaryCommandValidator.cs
      GetStoreSummary/
        GetStoreSummaryQuery.cs
        GetStoreSummaryQueryHandler.cs
        GetStoreSummaryResponse.cs
      DomainEventHandlers/
        StoreSummaryRefreshedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnVendorApprovedHandler.cs
      OnVendorSuspendedHandler.cs
      OnVendorReinstatedHandler.cs
      OnVendorProfileChangedHandler.cs
      OnStockAdjustedHandler.cs
      OnReservationReleasedHandler.cs
      OnItemRestockedHandler.cs
      OnPriceChangedHandler.cs
      OnPromotionExpiredHandler.cs
      OnReviewPublishedHandler.cs
    Abstractions/
      ICatalogUnitOfWork.cs
  Orbit.Modules.Catalog.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      CatalogDbContext.cs  # schema: catalog
      CatalogDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    Categories/
      CategoryConfiguration.cs
      CategoryRepository.cs
    Products/
      ProductConfiguration.cs
      ProductRepository.cs
      ProductSearchIndex.cs
    StoreCopies/
      StoreSummaryConfiguration.cs
    Messaging/
      CatalogConsumers.cs  # queue bindings
      CatalogOutboxConfiguration.cs
      CatalogInboxConfiguration.cs
    Caching/
      ListingCache.cs
      CacheTagInvalidator.cs
    Media/
      BlobMediaStorage.cs
      VirusScanClient.cs
    CatalogModule.cs  # DI registration
    CatalogOptions.cs
  Orbit.Modules.Catalog.Presentation/  # minimal API endpoints
    CatalogEndpoints.cs  # MapGroup and policies
    Categories/
      CreateCategoryEndpoint.cs
      UpdateAttributeTemplateEndpoint.cs
      GetCategoryTreeEndpoint.cs
      CreateCategoryRequest.cs
      UpdateAttributeTemplateRequest.cs
    Products/
      CreateProductDraftEndpoint.cs
      UpdateProductEndpoint.cs
      SubmitProductEndpoint.cs
      ApproveProductEndpoint.cs
      RejectProductEndpoint.cs
      UnpublishProductEndpoint.cs
      ImportProductsCsvEndpoint.cs
      GetProductEndpoint.cs
      SearchListingsEndpoint.cs
      GetListingDetailsEndpoint.cs
      ListVendorProductsEndpoint.cs
      CreateProductDraftRequest.cs
      UpdateProductRequest.cs
      SubmitProductRequest.cs
      ApproveProductRequest.cs
      RejectProductRequest.cs
      UnpublishProductRequest.cs
      ImportProductsCsvRequest.cs
    StoreCopies/
      RefreshStoreSummaryEndpoint.cs
      GetStoreSummaryEndpoint.cs
      RefreshStoreSummaryRequest.cs
```
