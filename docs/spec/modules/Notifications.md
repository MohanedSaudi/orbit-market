# Module: Notifications

- Subdomain type: **generic**
- Style: Vertical slice, one folder per use case
- Schema: `notifications`
- Note: vertical slice
- Public API: `INotificationsApi` in `Orbit.Modules.Notifications.Contracts`

## Use-case slices

UpdatePreferences, ListMyNotifications, ManageTemplates, RetryFailedNotifications

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| OrderCancelled | Void or refund, release stock, revert coupon, notify | Payments, Inventory, Pricing, Notifications |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|

## Integration events consumed

- `UserRegistered` (from Identity)
- `EmailVerified` (from Identity)
- `SecurityIncidentRaised` (from Identity)
- `OrderGroupPlaced` (from Ordering)
- `OrderConfirmed` (from Ordering)
- `OrderShipped` (from Ordering)
- `OrderCancelled` (from Ordering)
- `PaymentFailed` (from Payments)
- `RefundIssued` (from Payments)
- `PayoutSent` (from Payments)
- `PayoutFailed` (from Payments)
- `StockLow` (from Inventory)
- `VendorApproved` (from Vendors)
- `VendorRejected` (from Vendors)
- `VendorSuspended` (from Vendors)
- `ReconciliationDiscrepancyFound` (from Payments)
- `ReturnApproved` (from Ordering)
- `ReviewSubmitted` (from Reviews)

## User stories

- **US-IAM-01** [R1] As a guest, I want to register and verify my email, so that I can place orders.
  - Given a new email, when I submit valid data, then an account is created, a verification email is sent and checkout stays blocked until verified
  - Given an email that already exists, when I register, then the response is identical to a new registration (no account enumeration)
- **US-VEN-01** [R1] As a prospective vendor, I want to submit my business documents, so that I can be approved to sell.
  - Given complete documents, when I submit, then the application is Pending and reviewers are notified
  - Given a mandatory document is missing, when I submit, then the response lists each missing item as ProblemDetails

## Expected files

```
Notifications/  # vertical slice
  Orbit.Modules.Notifications.Contracts/
    INotificationsApi.cs
  Orbit.Modules.Notifications/  # one folder per use case
    UpdatePreferences/
      UpdatePreferencesEndpoint.cs
      UpdatePreferencesRequest.cs
      UpdatePreferencesHandler.cs
      UpdatePreferencesValidator.cs
      UpdatePreferencesResponse.cs
    ListMyNotifications/
      ListMyNotificationsEndpoint.cs
      ListMyNotificationsRequest.cs
      ListMyNotificationsHandler.cs
      ListMyNotificationsValidator.cs
      ListMyNotificationsResponse.cs
    ManageTemplates/
      ManageTemplatesEndpoint.cs
      ManageTemplatesRequest.cs
      ManageTemplatesHandler.cs
      ManageTemplatesValidator.cs
      ManageTemplatesResponse.cs
    RetryFailedNotifications/
      RetryFailedNotificationsEndpoint.cs
      RetryFailedNotificationsRequest.cs
      RetryFailedNotificationsHandler.cs
      RetryFailedNotificationsValidator.cs
      RetryFailedNotificationsResponse.cs
    NotificationRequest.cs
    Template.cs
    Preference.cs
    Channels/
      EmailSender.cs
      SmsSender.cs
      PushSender.cs
    Rendering/
      TemplateRenderer.cs
      LocalizedTemplateStore.cs
    Jobs/  # Hangfire
      RetryFailedNotificationsJob.cs
    Consumers/
      OnUserRegisteredHandler.cs
      OnEmailVerifiedHandler.cs
      OnSecurityIncidentRaisedHandler.cs
      OnOrderGroupPlacedHandler.cs
      OnOrderConfirmedHandler.cs
      OnOrderShippedHandler.cs
      OnOrderCancelledHandler.cs
      OnPaymentFailedHandler.cs
      OnRefundIssuedHandler.cs
      OnPayoutSentHandler.cs
      OnPayoutFailedHandler.cs
      OnStockLowHandler.cs
      OnVendorApprovedHandler.cs
      OnVendorRejectedHandler.cs
      OnVendorSuspendedHandler.cs
      OnReconciliationDiscrepancyFoundHandler.cs
      OnReturnApprovedHandler.cs
      OnReviewSubmittedHandler.cs
    Persistence/
      NotificationsDbContext.cs
      Migrations/
        0001_Initial.cs
    NotificationsModule.cs
    NotificationsEndpoints.cs
```
