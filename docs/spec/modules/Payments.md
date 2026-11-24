# Module: Payments

- Subdomain type: **core**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `payments`
- Note: ledger, escrow, payouts: strictest tests
- Public API: `IPaymentsApi` in `Orbit.Modules.Payments.Contracts`

## Features, aggregates and use cases

### PaymentIntents
- Domain types: PaymentIntent, PaymentStatus, ProviderReference, PaymentErrors, IPaymentIntentRepository
- Domain events: PaymentAuthorized, PaymentFailed, PaymentCaptured, PaymentVoided, RefundIssued
- Commands: AuthorizePayment, CapturePayment, VoidAuthorization, RefundPayment
- Queries: GetPaymentIntent

### Ledger
- Domain types: LedgerAccount, JournalEntry, JournalLine, AccountType, LedgerErrors, IJournalEntryRepository
- Domain events: EscrowReleased, CommissionCharged, VendorBalanceCredited, LedgerReversalPosted
- Commands: PostJournalEntry, ReverseEntry, ReleaseEscrow, ChargeCommission
- Queries: GetTrialBalance, GetAccountStatement, GetVendorBalance

### Payouts
- Domain types: PayoutBatch, PayoutLine, BankAccount, PayoutErrors, IPayoutBatchRepository
- Domain events: PayoutBatchBuilt, PayoutBatchApproved, PayoutSent, PayoutFailed
- Commands: BuildPayoutBatch, ApprovePayoutBatch, SendPayouts, ChangeBankDetails
- Queries: GetPayoutBatch, ListVendorPayouts

### Disputes
- Domain types: Chargeback, Evidence, ChargebackStatus
- Domain events: ChargebackOpened
- Commands: OpenChargeback, SubmitEvidence
- Queries: GetChargeback

### Reconciliation
- Domain types: ReconciliationRun, Discrepancy
- Domain events: ReconciliationDiscrepancyFound
- Commands: RunReconciliation
- Queries: GetReconciliationReport

### Commission (R2 — category rates & rate resolver; R1 uses single configurable rate)
- Domain types: CategoryCommissionRate, CommissionRateResolver
- Commands: SetCategoryCommissionRate
- Queries: ResolveCommissionRate

### Ads Ledger (R2 — `AdWalletLiability` & `AdRevenue` accounts; settles via `AdTopUpPaid`, `PlacementBooked`, batched `AdSpendSettled`)

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| PaymentIntent (Payments) | Authorize, Capture, Void, Refund | PaymentAuthorized, PaymentCaptured, RefundIssued | Refund total never exceeds captured total |
| JournalEntry (Payments) | Post, Reverse | EntryPosted, LedgerReversalPosted | Debits equal credits, entries immutable |
| PayoutBatch (Payments) | Build, Approve, Send | PayoutBatchApproved, PayoutSent | Approver differs from reviewer, each vendor paid once per batch |

## Policies handled here

| Whenever | Then | Owner |
|---|---|---|
| OrderCancelled | Void or refund, release stock, revert coupon, notify | Payments, Inventory, Pricing, Notifications |
| ShipmentCreated | Capture the payment | Payments |
| ReturnWindowClosed | Release escrow, charge commission | Payments |
| ReturnReceived | Inspect stock, issue refund | Inventory, Payments |
| VendorSuspended | Hide listings, block payouts | Catalog, Payments |
| PayoutFailed | Restore vendor balance, alert Finance | Payments |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `PaymentAuthorized` | Provider authorizes | Ordering: place sub-orders<br>Reporting: authorization rate |
| `PaymentFailed` | Provider declines | Ordering: release stock, revert coupon, reject<br>Notifications: ask buyer to retry |
| `PaymentCaptured` | Capture on shipment | Ordering: mark paid<br>Reporting: revenue |
| `PaymentVoided` | Authorization voided | Notifications: confirm to buyer<br>Reporting: voids |
| `RefundIssued` | Refund completed | Ordering: mark refunded<br>Notifications: refund confirmation<br>Reporting: refund report |
| `EscrowReleased` | Return window closed | Payments: charge commission<br>Notifications: payout forecast update<br>Reporting: escrow report |
| `CommissionCharged` | Commission posted | Reporting: take rate |
| `VendorBalanceCredited` | Balance increased | Reporting: vendor dashboard |
| `LedgerReversalPosted` | Refund or correction | Reporting: finance reports |
| `PayoutBatchBuilt` | Nightly job | Notifications: alert Finance for review |
| `PayoutBatchApproved` | Second officer approves | Payments: send payouts to the bank |
| `PayoutSent` | Bank accepts | Notifications: tell vendor<br>Reporting: payouts |
| `PayoutFailed` | Bank rejects | Payments: restore vendor balance<br>Notifications: alert Finance and vendor |
| `ReconciliationDiscrepancyFound` | Daily job finds a difference | Notifications: alert Finance and open a ticket |
| `ChargebackOpened` | Provider notifies | Payments: hold vendor payout for the amount<br>Ordering: flag the order<br>Notifications: alert Support |

## Integration events consumed

- `OrderGroupPlaced` (from Ordering)
- `OrderCancelled` (from Ordering)
- `LineCancelled` (from Ordering)
- `ShipmentCreated` (from Fulfillment)
- `ReturnCompleted` (from Ordering — **single return-refund trigger; never refund on `ReturnReceived`**)
- `ReturnWindowClosed` (from Ordering)
- `ReservationExpired` (from Inventory)
- `VendorSuspended` (from Vendors)
- `VendorReinstated` (from Vendors)
- `VendorTierChanged` (from Vendors)
- `VendorPlanChanged` (from Vendors, R2)
- `PlacementBooked` (from Ads, R2)
- `AdSpendSettled` (from Ads, R2 batched click settlement)
- `ItemMarkedDamaged` (from Inventory)
- `DeliveryFailed` (from Fulfillment)

> **Security note (`AR-04`):** Internal commands (`AuthorizePayment`, `CapturePayment`, `VoidAuthorization`, `PostJournalEntry`, `ReleaseEscrow`, `ChargeCommission`, `BuildPayoutBatch`, `SendPayouts`) are invoked via `IPaymentsApi`, Hangfire jobs, or integration event handlers — **never** exposed as public HTTP endpoints. Also publishes `AdTopUpPaid` (R2) and `LatePaymentAuthorized` auto-void handling (`ADR-0017`).

## User stories

- **US-PRC-06** [R2] As a vendor, I want returns to refund the exact discounted amount, so that accounting stays correct.
  - Given an order with a coupon, when one line is returned, then the refund equals that line’s allocated net amount and commission is reversed proportionally
- **US-VEN-05** [R2] As a vendor, I want to subscribe to Pro, so that I pay less commission.
  - Given an active Pro plan, when a new order is placed, then the frozen rate includes the plan reduction
- **US-IAM-05** [R1] As a vendor owner, I want to be asked for MFA before changing bank details, so that a hijacked session cannot redirect my money.
  - Given I signed in with a password only, when I change payout bank details, then I must pass MFA first, and payouts to the new account wait for the cooling-off period
- **US-ORD-01** [R1] As a buyer, I want to pay for items from several vendors in one checkout, so that buying is simple.
  - Given a valid cart, when I confirm, then one order group with one sub-order per vendor exists, stock is reserved and payment is authorized
  - Given I double-click confirm, when both requests arrive, then only one order group exists
- **US-ORD-02** [R1] As a buyer, I want to cancel before packing, so that I am not charged for unwanted items.
  - Given a Confirmed order, when I cancel, then the authorization is voided, stock is released and I get a confirmation
  - Given a Shipped order, when I cancel, then I get 409 with a pointer to the return flow
- **US-ORD-04** [R2] As a vendor, I want to cancel one line for stock-out, so that the rest of the order still ships.
  - Given an order with 3 lines, when I cancel 1, then only that line is voided and the other two proceed
- **US-PAY-01** [R1] As a vendor, I want funds released after the return window, so that I am paid for delivered goods.
  - Given a delivered order, when the return window closes, then escrow is released, commission is charged and my balance is credited
- **US-PAY-02** [R1] As the platform, I want duplicate provider webhooks ignored, so that money never moves twice.
  - Given the same provider event twice, when both arrive, then the ledger changes once
- **US-PAY-03** [R1] As a finance officer, I want a daily reconciliation, so that discrepancies are caught.
  - Given yesterday’s provider report, when reconciliation runs, then any difference raises an alert and a ticket
- **US-PAY-04** [R2] As the company, I want payouts approved by two people, so that one person cannot send money alone.
  - Given a built batch, when its reviewer tries to approve, then it is refused
  - Given a different officer, when approves with step-up MFA, then the batch is sent with an idempotency key
- **US-RPT-02** [R1] As a finance officer, I want a trial balance as of any date, so that I can close the books.
  - Given any date, when I request the report, then debits equal credits and the numbers come from the ledger

## Expected files

```
Payments/  # ledger, escrow, payouts: strictest tests
  Orbit.Modules.Payments.Contracts/  # public surface: the only project other modules may reference
    IPaymentsApi.cs  # synchronous public API
    Dtos/
      PaymentIntentsDto.cs
      LedgerDto.cs
      PayoutsDto.cs
      DisputesDto.cs
      ReconciliationDto.cs
    IntegrationEvents/
      PaymentAuthorizedIntegrationEvent.cs
      PaymentFailedIntegrationEvent.cs
      PaymentCapturedIntegrationEvent.cs
      PaymentVoidedIntegrationEvent.cs
      RefundIssuedIntegrationEvent.cs
      EscrowReleasedIntegrationEvent.cs
      CommissionChargedIntegrationEvent.cs
      VendorBalanceCreditedIntegrationEvent.cs
      LedgerReversalPostedIntegrationEvent.cs
      PayoutBatchBuiltIntegrationEvent.cs
      PayoutBatchApprovedIntegrationEvent.cs
      PayoutSentIntegrationEvent.cs
      PayoutFailedIntegrationEvent.cs
      ReconciliationDiscrepancyFoundIntegrationEvent.cs
      ChargebackOpenedIntegrationEvent.cs
  Orbit.Modules.Payments.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    PaymentIntents/
      PaymentIntent.cs
      PaymentStatus.cs
      ProviderReference.cs
      PaymentErrors.cs
      IPaymentIntentRepository.cs
      Events/
        PaymentAuthorizedDomainEvent.cs
        PaymentFailedDomainEvent.cs
        PaymentCapturedDomainEvent.cs
        PaymentVoidedDomainEvent.cs
        RefundIssuedDomainEvent.cs
    Ledger/
      LedgerAccount.cs
      JournalEntry.cs
      JournalLine.cs
      AccountType.cs
      LedgerErrors.cs
      IJournalEntryRepository.cs
      Events/
        EscrowReleasedDomainEvent.cs
        CommissionChargedDomainEvent.cs
        VendorBalanceCreditedDomainEvent.cs
        LedgerReversalPostedDomainEvent.cs
    Payouts/
      PayoutBatch.cs
      PayoutLine.cs
      BankAccount.cs
      PayoutErrors.cs
      IPayoutBatchRepository.cs
      Events/
        PayoutBatchBuiltDomainEvent.cs
        PayoutBatchApprovedDomainEvent.cs
        PayoutSentDomainEvent.cs
        PayoutFailedDomainEvent.cs
    Disputes/
      Chargeback.cs
      Evidence.cs
      ChargebackStatus.cs
      Events/
        ChargebackOpenedDomainEvent.cs
    Reconciliation/
      ReconciliationRun.cs
      Discrepancy.cs
      Events/
        ReconciliationDiscrepancyFoundDomainEvent.cs
  Orbit.Modules.Payments.Application/  # use cases, one folder per use case
    PublicApi/
      PaymentsApi.cs  # implements the Contracts interface
    PaymentIntents/
      AuthorizePayment/
        AuthorizePaymentCommand.cs
        AuthorizePaymentCommandHandler.cs
        AuthorizePaymentCommandValidator.cs
      CapturePayment/
        CapturePaymentCommand.cs
        CapturePaymentCommandHandler.cs
        CapturePaymentCommandValidator.cs
      VoidAuthorization/
        VoidAuthorizationCommand.cs
        VoidAuthorizationCommandHandler.cs
        VoidAuthorizationCommandValidator.cs
      RefundPayment/
        RefundPaymentCommand.cs
        RefundPaymentCommandHandler.cs
        RefundPaymentCommandValidator.cs
      GetPaymentIntent/
        GetPaymentIntentQuery.cs
        GetPaymentIntentQueryHandler.cs
        GetPaymentIntentResponse.cs
      DomainEventHandlers/
        PaymentAuthorizedDomainEventHandler.cs
        PaymentFailedDomainEventHandler.cs
        PaymentCapturedDomainEventHandler.cs
        PaymentVoidedDomainEventHandler.cs
        RefundIssuedDomainEventHandler.cs
    Ledger/
      PostJournalEntry/
        PostJournalEntryCommand.cs
        PostJournalEntryCommandHandler.cs
        PostJournalEntryCommandValidator.cs
      ReverseEntry/
        ReverseEntryCommand.cs
        ReverseEntryCommandHandler.cs
        ReverseEntryCommandValidator.cs
      ReleaseEscrow/
        ReleaseEscrowCommand.cs
        ReleaseEscrowCommandHandler.cs
        ReleaseEscrowCommandValidator.cs
      ChargeCommission/
        ChargeCommissionCommand.cs
        ChargeCommissionCommandHandler.cs
        ChargeCommissionCommandValidator.cs
      GetTrialBalance/
        GetTrialBalanceQuery.cs
        GetTrialBalanceQueryHandler.cs
        GetTrialBalanceResponse.cs
      GetAccountStatement/
        GetAccountStatementQuery.cs
        GetAccountStatementQueryHandler.cs
        GetAccountStatementResponse.cs
      GetVendorBalance/
        GetVendorBalanceQuery.cs
        GetVendorBalanceQueryHandler.cs
        GetVendorBalanceResponse.cs
      DomainEventHandlers/
        EscrowReleasedDomainEventHandler.cs
        CommissionChargedDomainEventHandler.cs
        VendorBalanceCreditedDomainEventHandler.cs
        LedgerReversalPostedDomainEventHandler.cs
    Payouts/
      BuildPayoutBatch/
        BuildPayoutBatchCommand.cs
        BuildPayoutBatchCommandHandler.cs
        BuildPayoutBatchCommandValidator.cs
      ApprovePayoutBatch/
        ApprovePayoutBatchCommand.cs
        ApprovePayoutBatchCommandHandler.cs
        ApprovePayoutBatchCommandValidator.cs
      SendPayouts/
        SendPayoutsCommand.cs
        SendPayoutsCommandHandler.cs
        SendPayoutsCommandValidator.cs
      ChangeBankDetails/
        ChangeBankDetailsCommand.cs
        ChangeBankDetailsCommandHandler.cs
        ChangeBankDetailsCommandValidator.cs
      GetPayoutBatch/
        GetPayoutBatchQuery.cs
        GetPayoutBatchQueryHandler.cs
        GetPayoutBatchResponse.cs
      ListVendorPayouts/
        ListVendorPayoutsQuery.cs
        ListVendorPayoutsQueryHandler.cs
        ListVendorPayoutsResponse.cs
      DomainEventHandlers/
        PayoutBatchBuiltDomainEventHandler.cs
        PayoutBatchApprovedDomainEventHandler.cs
        PayoutSentDomainEventHandler.cs
        PayoutFailedDomainEventHandler.cs
    Disputes/
      OpenChargeback/
        OpenChargebackCommand.cs
        OpenChargebackCommandHandler.cs
        OpenChargebackCommandValidator.cs
      SubmitEvidence/
        SubmitEvidenceCommand.cs
        SubmitEvidenceCommandHandler.cs
        SubmitEvidenceCommandValidator.cs
      GetChargeback/
        GetChargebackQuery.cs
        GetChargebackQueryHandler.cs
        GetChargebackResponse.cs
      DomainEventHandlers/
        ChargebackOpenedDomainEventHandler.cs
    Reconciliation/
      RunReconciliation/
        RunReconciliationCommand.cs
        RunReconciliationCommandHandler.cs
        RunReconciliationCommandValidator.cs
      GetReconciliationReport/
        GetReconciliationReportQuery.cs
        GetReconciliationReportQueryHandler.cs
        GetReconciliationReportResponse.cs
      DomainEventHandlers/
        ReconciliationDiscrepancyFoundDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnOrderGroupPlacedHandler.cs
      OnOrderCancelledHandler.cs
      OnLineCancelledHandler.cs
      OnShipmentCreatedHandler.cs
      OnReturnReceivedHandler.cs
      OnReturnCompletedHandler.cs
      OnReturnWindowClosedHandler.cs
      OnReservationExpiredHandler.cs
      OnVendorSuspendedHandler.cs
      OnVendorReinstatedHandler.cs
      OnVendorTierChangedHandler.cs
      OnItemMarkedDamagedHandler.cs
      OnDeliveryFailedHandler.cs
    Abstractions/
      IPaymentsUnitOfWork.cs
  Orbit.Modules.Payments.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      PaymentsDbContext.cs  # schema: payments
      PaymentsDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    PaymentIntents/
      PaymentIntentConfiguration.cs
      PaymentIntentRepository.cs
    Ledger/
      JournalEntryConfiguration.cs
      LedgerAccountConfiguration.cs
      JournalEntryRepository.cs
      BalanceCheckTrigger.sql
    Payouts/
      PayoutBatchConfiguration.cs
      PayoutBatchRepository.cs
    Disputes/
      ChargebackConfiguration.cs
    Reconciliation/
      ReconciliationRunConfiguration.cs
    Messaging/
      PaymentsConsumers.cs  # queue bindings
      PaymentsOutboxConfiguration.cs
      PaymentsInboxConfiguration.cs
    Providers/  # anti-corruption layer
      PaymentProviderGateway.cs
      ProviderModelMapper.cs
      ProviderWebhookVerifier.cs
      BankTransferGateway.cs
    Jobs/  # Hangfire
      BuildPayoutBatchJob.cs
      ReconciliationJob.cs
    PaymentsModule.cs  # DI registration
    PaymentsOptions.cs
  Orbit.Modules.Payments.Presentation/  # minimal API endpoints
    PaymentsEndpoints.cs  # MapGroup and policies
    PaymentIntents/
      AuthorizePaymentEndpoint.cs
      CapturePaymentEndpoint.cs
      VoidAuthorizationEndpoint.cs
      RefundPaymentEndpoint.cs
      GetPaymentIntentEndpoint.cs
      AuthorizePaymentRequest.cs
      CapturePaymentRequest.cs
      VoidAuthorizationRequest.cs
      RefundPaymentRequest.cs
    Ledger/
      PostJournalEntryEndpoint.cs
      ReverseEntryEndpoint.cs
      ReleaseEscrowEndpoint.cs
      ChargeCommissionEndpoint.cs
      GetTrialBalanceEndpoint.cs
      GetAccountStatementEndpoint.cs
      GetVendorBalanceEndpoint.cs
      PostJournalEntryRequest.cs
      ReverseEntryRequest.cs
      ReleaseEscrowRequest.cs
      ChargeCommissionRequest.cs
    Payouts/
      BuildPayoutBatchEndpoint.cs
      ApprovePayoutBatchEndpoint.cs
      SendPayoutsEndpoint.cs
      ChangeBankDetailsEndpoint.cs
      GetPayoutBatchEndpoint.cs
      ListVendorPayoutsEndpoint.cs
      BuildPayoutBatchRequest.cs
      ApprovePayoutBatchRequest.cs
      SendPayoutsRequest.cs
      ChangeBankDetailsRequest.cs
    Disputes/
      OpenChargebackEndpoint.cs
      SubmitEvidenceEndpoint.cs
      GetChargebackEndpoint.cs
      OpenChargebackRequest.cs
      SubmitEvidenceRequest.cs
    Reconciliation/
      RunReconciliationEndpoint.cs
      GetReconciliationReportEndpoint.cs
      RunReconciliationRequest.cs
    Webhooks/
      ProviderWebhookEndpoint.cs
```
