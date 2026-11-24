# Module: Reporting

- Subdomain type: **generic**
- Style: Vertical slice, one folder per use case
- Schema: `reporting`
- Note: vertical slice
- Public API: `IReportingApi` in `Orbit.Modules.Reporting.Contracts`

## Use-case slices

VendorDashboard, AdminDashboard, FinanceTrialBalance, ExportReport, RebuildProjection

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| ProductPublished | Create stock items and price entries, update counters | Inventory, Pricing, Reporting |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|

## Integration events consumed

- `ProductPublished` (from Catalog)
- `CheckoutStarted` (from Ordering)
- `OrderGroupPlaced` (from Ordering)
- `OrderCancelled` (from Ordering)
- `OrderCompleted` (from Ordering)
- `PaymentCaptured` (from Payments)
- `RefundIssued` (from Payments)
- `EscrowReleased` (from Payments)
- `CommissionCharged` (from Payments)
- `PayoutSent` (from Payments)
- `StockAdjusted` (from Inventory)
- `CouponRedeemed` (from Pricing, R2)
- `VendorApplicationSubmitted` (from Vendors), `UserRegistered` / `SecurityIncidentRaised` / `AccountLocked` (from Identity)
- `OrderShipped` / `OrderDelivered` (from Ordering), `PaymentAuthorized` / `PaymentVoided` / `LedgerReversalPosted` / `VendorBalanceCredited` (from Payments)
- `ReviewPublished` (from Reviews, R2)
- `CampaignActivated` / `CampaignPaused` / `PlacementExpired` / `AdClickCharged` / `InvalidClickDiscarded` (from Ads, R2)

## User stories

- **US-RPT-01** [R1] As a vendor owner, I want a dashboard of sales and payout forecast, so that I can plan.
  - Given sales today, when I open the dashboard, then figures are at most 60 seconds old and show an as-of time

## Expected files

```
Reporting/  # vertical slice
  Orbit.Modules.Reporting.Contracts/
    IReportingApi.cs
  Orbit.Modules.Reporting/  # one folder per use case
    VendorDashboard/
      VendorDashboardEndpoint.cs
      VendorDashboardRequest.cs
      VendorDashboardHandler.cs
      VendorDashboardValidator.cs
      VendorDashboardResponse.cs
    AdminDashboard/
      AdminDashboardEndpoint.cs
      AdminDashboardRequest.cs
      AdminDashboardHandler.cs
      AdminDashboardValidator.cs
      AdminDashboardResponse.cs
    FinanceTrialBalance/
      FinanceTrialBalanceEndpoint.cs
      FinanceTrialBalanceRequest.cs
      FinanceTrialBalanceHandler.cs
      FinanceTrialBalanceValidator.cs
      FinanceTrialBalanceResponse.cs
    ExportReport/
      ExportReportEndpoint.cs
      ExportReportRequest.cs
      ExportReportHandler.cs
      ExportReportValidator.cs
      ExportReportResponse.cs
    RebuildProjection/
      RebuildProjectionEndpoint.cs
      RebuildProjectionRequest.cs
      RebuildProjectionHandler.cs
      RebuildProjectionValidator.cs
      RebuildProjectionResponse.cs
    Projections/  # rebuildable from events
      DailyVendorSalesProjection.cs
      FunnelProjection.cs
      GmvProjection.cs
      RefundReportProjection.cs
      TakeRateProjection.cs
      StockMovementProjection.cs
      CatalogCounterProjection.cs
    Exports/
      CsvExporter.cs
      XlsxExporter.cs
      PdfExporter.cs
      ExportJob.cs
    Consumers/
      OnProductPublishedHandler.cs
      OnCheckoutStartedHandler.cs
      OnOrderGroupPlacedHandler.cs
      OnOrderCancelledHandler.cs
      OnOrderCompletedHandler.cs
      OnPaymentCapturedHandler.cs
      OnRefundIssuedHandler.cs
      OnEscrowReleasedHandler.cs
      OnCommissionChargedHandler.cs
      OnPayoutSentHandler.cs
      OnStockAdjustedHandler.cs
      OnCouponRedeemedHandler.cs
    Persistence/
      ReportingDbContext.cs
      Migrations/
        0001_Initial.cs
    ReportingModule.cs
    ReportingEndpoints.cs
```
