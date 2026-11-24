# Module: Ads

- Subdomain type: **core**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `ads`
- Note: new module
- Public API: `IAdsApi` in `Orbit.Modules.Ads.Contracts`

## Features, aggregates and use cases

### Campaigns
- Domain types: Campaign, CampaignStatus, Bid, DailyBudget, TargetingRule, CampaignErrors, ICampaignRepository
- Domain events: CampaignCreated, CampaignActivated, CampaignPaused, CampaignBudgetExhausted
- Commands: CreateCampaign, UpdateBid, PauseCampaign, ResumeCampaign
- Queries: GetCampaign, ListVendorCampaigns, GetCampaignPerformance

### Placements
- Domain types: PlacementSlot, PlacementBooking, SlotCalendar, BookingErrors, IPlacementBookingRepository
- Domain events: PlacementBooked, PlacementExpired, PlacementCancelled
- Commands: BookPlacement, CancelPlacement, ExpirePlacements
- Queries: ListAvailableSlots, ListMyBookings

### Wallet
- Domain types: AdWallet, WalletEntry, WalletErrors, IAdWalletRepository
- Domain events: AdWalletToppedUp, AdWalletLow
- Commands: TopUpAdWallet, TransferFromSalesBalance
- Queries: GetAdWallet, GetWalletStatement

### Auction
- Domain types: AuctionEngine, QualityScore, RankingPolicy, SecondPricePolicy
- Domain events: AdImpressionServed
- Commands: RecordImpressionBatch
- Queries: GetSponsoredSlots

### Clicks
- Domain types: AdClick, ClickValidity, ClickDeduplicationPolicy
- Domain events: AdClickCharged, InvalidClickDiscarded
- Commands: RecordClick
- Queries: GetClickReport

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `CampaignActivated` | Vendor starts a campaign | Catalog: include it in sponsored eligibility<br>Reporting: campaign counters |
| `CampaignPaused` | Vendor, stock-out or suspension | Reporting: pause reason |
| `CampaignBudgetExhausted` | Daily budget used up | Notifications: tell the vendor<br>Ads: stop serving until reset |
| `PlacementBooked` | Fixed slot booked | Payments: charge booking fee to the ad wallet<br>Catalog: schedule the banner |
| `PlacementExpired` | Booked period ends | Catalog: remove the banner<br>Reporting: placement report |
| `AdWalletToppedUp` | - | - |
| `AdWalletLow` | Balance below the vendor’s threshold | Notifications: warn the vendor<br>Ads: keep serving until zero |
| `AdClickCharged` | Valid click billed atomically in `Ads.AdWallet` | Reporting: spend and clicks *(Payments ledger settles via batched `AdSpendSettled`)* |
| `AdSpendSettled` | Periodic (e.g., hourly) campaign spend rollup | Payments: post `AdWalletLiability` to `AdRevenue` journal entry |
| `InvalidClickDiscarded` | Click failed validation | Reporting: fraud report |

## Integration events consumed

- `AdTopUpPaid` (from Payments)
- `ProductUnpublished` (from Catalog)
- `StockAdjusted` (from Inventory)
- `VendorSuspended` (from Vendors)
- `VendorReinstated` (from Vendors)
- `ReviewPublished` (from Reviews)
- `OrderCompleted` (from Ordering)

## User stories

- **US-ADS-01** [R2] As a vendor, I want to book the homepage banner for 7 days, so that I get visibility.
  - Given an available slot, when I book it, then it is reserved and charged
  - Given the slot is already booked, when I try to book it, then I get a conflict response
- **US-ADS-02** [R2] As a vendor, I want a pay-per-click campaign with a bid and a daily budget, so that I control spend.
  - Given a running campaign, when a shopper clicks a sponsored result, then I am charged the second-price amount
- **US-ADS-03** [R2] As a vendor, I want my daily budget never exceeded, so that I am not overcharged.
  - Given 1 click of budget left, when 50 shoppers click at once, then exactly one click is charged
- **US-ADS-04** [R2] As the platform, I want invalid clicks discarded, so that vendors are not charged for fraud.
  - Given two clicks from the same session on one ad within the window, when both arrive, then only the first is charged

## Expected files

```
Ads/  # new module
  Orbit.Modules.Ads.Contracts/  # public surface: the only project other modules may reference
    IAdsApi.cs  # synchronous public API
    Dtos/
      CampaignsDto.cs
      PlacementsDto.cs
      WalletDto.cs
      AuctionDto.cs
      ClicksDto.cs
    IntegrationEvents/
      CampaignActivatedIntegrationEvent.cs
      CampaignPausedIntegrationEvent.cs
      CampaignBudgetExhaustedIntegrationEvent.cs
      PlacementBookedIntegrationEvent.cs
      PlacementExpiredIntegrationEvent.cs
      AdWalletToppedUpIntegrationEvent.cs
      AdWalletLowIntegrationEvent.cs
      AdClickChargedIntegrationEvent.cs
      InvalidClickDiscardedIntegrationEvent.cs
  Orbit.Modules.Ads.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    Campaigns/
      Campaign.cs
      CampaignStatus.cs
      Bid.cs
      DailyBudget.cs
      TargetingRule.cs
      CampaignErrors.cs
      ICampaignRepository.cs
      Events/
        CampaignCreatedDomainEvent.cs
        CampaignActivatedDomainEvent.cs
        CampaignPausedDomainEvent.cs
        CampaignBudgetExhaustedDomainEvent.cs
    Placements/
      PlacementSlot.cs
      PlacementBooking.cs
      SlotCalendar.cs
      BookingErrors.cs
      IPlacementBookingRepository.cs
      Events/
        PlacementBookedDomainEvent.cs
        PlacementExpiredDomainEvent.cs
        PlacementCancelledDomainEvent.cs
    Wallet/
      AdWallet.cs
      WalletEntry.cs
      WalletErrors.cs
      IAdWalletRepository.cs
      Events/
        AdWalletToppedUpDomainEvent.cs
        AdWalletLowDomainEvent.cs
    Auction/
      AuctionEngine.cs
      QualityScore.cs
      RankingPolicy.cs
      SecondPricePolicy.cs
      Events/
        AdImpressionServedDomainEvent.cs
    Clicks/
      AdClick.cs
      ClickValidity.cs
      ClickDeduplicationPolicy.cs
      Events/
        AdClickChargedDomainEvent.cs
        InvalidClickDiscardedDomainEvent.cs
  Orbit.Modules.Ads.Application/  # use cases, one folder per use case
    PublicApi/
      AdsApi.cs  # implements the Contracts interface
    Campaigns/
      CreateCampaign/
        CreateCampaignCommand.cs
        CreateCampaignCommandHandler.cs
        CreateCampaignCommandValidator.cs
      UpdateBid/
        UpdateBidCommand.cs
        UpdateBidCommandHandler.cs
        UpdateBidCommandValidator.cs
      PauseCampaign/
        PauseCampaignCommand.cs
        PauseCampaignCommandHandler.cs
        PauseCampaignCommandValidator.cs
      ResumeCampaign/
        ResumeCampaignCommand.cs
        ResumeCampaignCommandHandler.cs
        ResumeCampaignCommandValidator.cs
      GetCampaign/
        GetCampaignQuery.cs
        GetCampaignQueryHandler.cs
        GetCampaignResponse.cs
      ListVendorCampaigns/
        ListVendorCampaignsQuery.cs
        ListVendorCampaignsQueryHandler.cs
        ListVendorCampaignsResponse.cs
      GetCampaignPerformance/
        GetCampaignPerformanceQuery.cs
        GetCampaignPerformanceQueryHandler.cs
        GetCampaignPerformanceResponse.cs
      DomainEventHandlers/
        CampaignCreatedDomainEventHandler.cs
        CampaignActivatedDomainEventHandler.cs
        CampaignPausedDomainEventHandler.cs
        CampaignBudgetExhaustedDomainEventHandler.cs
    Placements/
      BookPlacement/
        BookPlacementCommand.cs
        BookPlacementCommandHandler.cs
        BookPlacementCommandValidator.cs
      CancelPlacement/
        CancelPlacementCommand.cs
        CancelPlacementCommandHandler.cs
        CancelPlacementCommandValidator.cs
      ExpirePlacements/
        ExpirePlacementsCommand.cs
        ExpirePlacementsCommandHandler.cs
        ExpirePlacementsCommandValidator.cs
      ListAvailableSlots/
        ListAvailableSlotsQuery.cs
        ListAvailableSlotsQueryHandler.cs
        ListAvailableSlotsResponse.cs
      ListMyBookings/
        ListMyBookingsQuery.cs
        ListMyBookingsQueryHandler.cs
        ListMyBookingsResponse.cs
      DomainEventHandlers/
        PlacementBookedDomainEventHandler.cs
        PlacementExpiredDomainEventHandler.cs
        PlacementCancelledDomainEventHandler.cs
    Wallet/
      TopUpAdWallet/
        TopUpAdWalletCommand.cs
        TopUpAdWalletCommandHandler.cs
        TopUpAdWalletCommandValidator.cs
      TransferFromSalesBalance/
        TransferFromSalesBalanceCommand.cs
        TransferFromSalesBalanceCommandHandler.cs
        TransferFromSalesBalanceCommandValidator.cs
      GetAdWallet/
        GetAdWalletQuery.cs
        GetAdWalletQueryHandler.cs
        GetAdWalletResponse.cs
      GetWalletStatement/
        GetWalletStatementQuery.cs
        GetWalletStatementQueryHandler.cs
        GetWalletStatementResponse.cs
      DomainEventHandlers/
        AdWalletToppedUpDomainEventHandler.cs
        AdWalletLowDomainEventHandler.cs
    Auction/
      RecordImpressionBatch/
        RecordImpressionBatchCommand.cs
        RecordImpressionBatchCommandHandler.cs
        RecordImpressionBatchCommandValidator.cs
      GetSponsoredSlots/
        GetSponsoredSlotsQuery.cs
        GetSponsoredSlotsQueryHandler.cs
        GetSponsoredSlotsResponse.cs
      DomainEventHandlers/
        AdImpressionServedDomainEventHandler.cs
    Clicks/
      RecordClick/
        RecordClickCommand.cs
        RecordClickCommandHandler.cs
        RecordClickCommandValidator.cs
      GetClickReport/
        GetClickReportQuery.cs
        GetClickReportQueryHandler.cs
        GetClickReportResponse.cs
      DomainEventHandlers/
        AdClickChargedDomainEventHandler.cs
        InvalidClickDiscardedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnAdTopUpPaidHandler.cs
      OnProductUnpublishedHandler.cs
      OnStockAdjustedHandler.cs
      OnVendorSuspendedHandler.cs
      OnVendorReinstatedHandler.cs
      OnReviewPublishedHandler.cs
      OnOrderCompletedHandler.cs
    Abstractions/
      IAdsUnitOfWork.cs
  Orbit.Modules.Ads.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      AdsDbContext.cs  # schema: ads
      AdsDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    Campaigns/
      CampaignConfiguration.cs
      CampaignRepository.cs
      AtomicBudgetCounter.cs
    Placements/
      PlacementBookingConfiguration.cs
      PlacementBookingRepository.cs
    Wallet/
      AdWalletConfiguration.cs
      AtomicWalletDebit.cs
    Auction/
      QualityScoreStore.cs
    Clicks/
      AdClickConfiguration.cs
      ClickLogWriter.cs
    Messaging/
      AdsConsumers.cs  # queue bindings
      AdsOutboxConfiguration.cs
      AdsInboxConfiguration.cs
    Jobs/  # Hangfire
      ExpirePlacementsJob.cs
      DailyBudgetResetJob.cs
      QualityScoreRefreshJob.cs
    Fraud/
      ClickFraudFilter.cs
      BotSignatureStore.cs
    AdsModule.cs  # DI registration
    AdsOptions.cs
  Orbit.Modules.Ads.Presentation/  # minimal API endpoints
    AdsEndpoints.cs  # MapGroup and policies
    Campaigns/
      CreateCampaignEndpoint.cs
      UpdateBidEndpoint.cs
      PauseCampaignEndpoint.cs
      ResumeCampaignEndpoint.cs
      GetCampaignEndpoint.cs
      ListVendorCampaignsEndpoint.cs
      GetCampaignPerformanceEndpoint.cs
      CreateCampaignRequest.cs
      UpdateBidRequest.cs
      PauseCampaignRequest.cs
      ResumeCampaignRequest.cs
    Placements/
      BookPlacementEndpoint.cs
      CancelPlacementEndpoint.cs
      ExpirePlacementsEndpoint.cs
      ListAvailableSlotsEndpoint.cs
      ListMyBookingsEndpoint.cs
      BookPlacementRequest.cs
      CancelPlacementRequest.cs
      ExpirePlacementsRequest.cs
    Wallet/
      TopUpAdWalletEndpoint.cs
      TransferFromSalesBalanceEndpoint.cs
      GetAdWalletEndpoint.cs
      GetWalletStatementEndpoint.cs
      TopUpAdWalletRequest.cs
      TransferFromSalesBalanceRequest.cs
    Auction/
      RecordImpressionBatchEndpoint.cs
      GetSponsoredSlotsEndpoint.cs
      RecordImpressionBatchRequest.cs
    Clicks/
      RecordClickEndpoint.cs
      GetClickReportEndpoint.cs
      RecordClickRequest.cs
```
