# Module: Vendors

- Subdomain type: **supporting**
- Style: Clean Architecture, five projects (Contracts, Domain, Application, Infrastructure, Presentation)
- Schema: `vendors`
- Note: onboarding, store membership, tiers
- Public API: `IVendorsApi` in `Orbit.Modules.Vendors.Contracts`

## Features, aggregates and use cases

### Applications
- Domain types: VendorApplication, ApplicationDocument, ApplicationStatus, ApplicationErrors, IVendorApplicationRepository
- Domain events: VendorApplicationSubmitted, VendorApproved, VendorRejected
- Commands: SubmitVendorApplication, ApproveApplication, RejectApplication
- Queries: GetApplication, ListPendingApplications

### Stores
- Domain types: Store, StoreMember, StoreStatus, StoreSettings, StoreErrors, IStoreRepository
- Domain events: VendorSuspended, VendorReinstated, VendorProfileChanged, StaffInvited
- Commands: UpdateStoreProfile, SuspendStore, ReinstateStore, InviteStaff, AcceptInvitation, RemoveStaff
- Queries: GetStore, ListStoreMembers, IsStoreActive

### Tiers
- Domain types: VendorTier, TierPolicy, VendorMetrics
- Domain events: VendorTierChanged
- Commands: RecalculateTiers
- Queries: GetVendorTier

### Plans (R2 — `US-VEN-05`)
- Domain types: SubscriptionPlan (`Basic`/`Pro`), PlanSubscription
- Domain events: VendorPlanChanged
- Commands: SubscribeProPlan, CancelProPlan
- Queries: GetVendorPlan

## Aggregate invariants

| Aggregate | Commands | Events | Invariants |
|---|---|---|---|
| Store (Vendors) | Approve, Suspend, InviteStaff | VendorApproved, VendorSuspended | One owner, staff roles scoped to the store |

## Integration events published

| Event | Raised when | Who reacts |
|---|---|---|
| `VendorApplicationSubmitted` | Vendor submits documents | Notifications: alert reviewers<br>Reporting: onboarding funnel |
| `VendorApproved` | Admin approves | Identity: grant VendorOwner role<br>Notifications: email vendor<br>Catalog: allow product creation |
| `VendorRejected` | Admin rejects with reason | Notifications: email the reason |
| `VendorSuspended` | Admin or policy suspends | Catalog: hide all listings<br>Payments: hold payouts<br>Ordering: stop new orders, flag open ones<br>Notifications: notify vendor |
| `VendorReinstated` | Suspension lifted | Catalog: restore listings<br>Payments: resume payouts |
| `VendorTierChanged` | Monthly tier job | Payments: use the new commission for new orders only<br>Notifications: tell vendor |
| `VendorProfileChanged` | Store name or policies edited | Catalog: refresh the store name copy and invalidate caches |
| `StaffInvited` | Owner invites staff | Notifications: invitation email<br>Identity: prepare role binding |

## Integration events consumed

- `OrderCompleted` (from Ordering)
- `LineCancelled` (from Ordering)
- `ReturnCompleted` (from Ordering)
- `ItemMarkedDamaged` (from Inventory)
- `ReviewPublished` (from Reviews)

## User stories

- **US-VEN-04** [R2] As a vendor, I want clear tier criteria and a grace month, so that I can plan.
  - Given a vendor below Silver criteria, when the monthly job runs, then they keep the tier for one more month and are warned
- **US-VEN-05** [R2] As a vendor, I want to subscribe to Pro, so that I pay less commission.
  - Given an active Pro plan, when a new order is placed, then the frozen rate includes the plan reduction
- **US-VEN-01** [R1] As a prospective vendor, I want to submit my business documents, so that I can be approved to sell.
  - Given complete documents, when I submit, then the application is Pending and reviewers are notified
  - Given a mandatory document is missing, when I submit, then the response lists each missing item as ProblemDetails
- **US-VEN-02** [R1] As an admin, I want to approve or reject an application with a reason, so that vendors are vetted and informed.
  - Given a pending application, when I approve, then a Store exists, the owner gets the VendorOwner role and receives an email
- **US-VEN-03** [R2] As a vendor, I want a performance tier, so that good service lowers my commission.
  - Given monthly metrics, when the tier job runs, then new orders use the new rate and existing orders keep their snapshot

## Expected files

```
Vendors/  # onboarding, store membership, tiers
  Orbit.Modules.Vendors.Contracts/  # public surface: the only project other modules may reference
    IVendorsApi.cs  # synchronous public API
    Dtos/
      ApplicationsDto.cs
      StoresDto.cs
      TiersDto.cs
    IntegrationEvents/
      VendorApplicationSubmittedIntegrationEvent.cs
      VendorApprovedIntegrationEvent.cs
      VendorRejectedIntegrationEvent.cs
      VendorSuspendedIntegrationEvent.cs
      VendorReinstatedIntegrationEvent.cs
      VendorTierChangedIntegrationEvent.cs
      VendorProfileChangedIntegrationEvent.cs
      StaffInvitedIntegrationEvent.cs
  Orbit.Modules.Vendors.Domain/  # aggregates, value objects, rules; references nothing but BuildingBlocks.Domain
    Applications/
      VendorApplication.cs
      ApplicationDocument.cs
      ApplicationStatus.cs
      ApplicationErrors.cs
      IVendorApplicationRepository.cs
      Events/
        VendorApplicationSubmittedDomainEvent.cs
        VendorApprovedDomainEvent.cs
        VendorRejectedDomainEvent.cs
    Stores/
      Store.cs
      StoreMember.cs
      StoreStatus.cs
      StoreSettings.cs
      StoreErrors.cs
      IStoreRepository.cs
      Events/
        VendorSuspendedDomainEvent.cs
        VendorReinstatedDomainEvent.cs
        VendorProfileChangedDomainEvent.cs
        StaffInvitedDomainEvent.cs
    Tiers/
      VendorTier.cs
      TierPolicy.cs
      VendorMetrics.cs
      Events/
        VendorTierChangedDomainEvent.cs
  Orbit.Modules.Vendors.Application/  # use cases, one folder per use case
    PublicApi/
      VendorsApi.cs  # implements the Contracts interface
    Applications/
      SubmitVendorApplication/
        SubmitVendorApplicationCommand.cs
        SubmitVendorApplicationCommandHandler.cs
        SubmitVendorApplicationCommandValidator.cs
      ApproveApplication/
        ApproveApplicationCommand.cs
        ApproveApplicationCommandHandler.cs
        ApproveApplicationCommandValidator.cs
      RejectApplication/
        RejectApplicationCommand.cs
        RejectApplicationCommandHandler.cs
        RejectApplicationCommandValidator.cs
      GetApplication/
        GetApplicationQuery.cs
        GetApplicationQueryHandler.cs
        GetApplicationResponse.cs
      ListPendingApplications/
        ListPendingApplicationsQuery.cs
        ListPendingApplicationsQueryHandler.cs
        ListPendingApplicationsResponse.cs
      DomainEventHandlers/
        VendorApplicationSubmittedDomainEventHandler.cs
        VendorApprovedDomainEventHandler.cs
        VendorRejectedDomainEventHandler.cs
    Stores/
      UpdateStoreProfile/
        UpdateStoreProfileCommand.cs
        UpdateStoreProfileCommandHandler.cs
        UpdateStoreProfileCommandValidator.cs
      SuspendStore/
        SuspendStoreCommand.cs
        SuspendStoreCommandHandler.cs
        SuspendStoreCommandValidator.cs
      ReinstateStore/
        ReinstateStoreCommand.cs
        ReinstateStoreCommandHandler.cs
        ReinstateStoreCommandValidator.cs
      InviteStaff/
        InviteStaffCommand.cs
        InviteStaffCommandHandler.cs
        InviteStaffCommandValidator.cs
      AcceptInvitation/
        AcceptInvitationCommand.cs
        AcceptInvitationCommandHandler.cs
        AcceptInvitationCommandValidator.cs
      RemoveStaff/
        RemoveStaffCommand.cs
        RemoveStaffCommandHandler.cs
        RemoveStaffCommandValidator.cs
      GetStore/
        GetStoreQuery.cs
        GetStoreQueryHandler.cs
        GetStoreResponse.cs
      ListStoreMembers/
        ListStoreMembersQuery.cs
        ListStoreMembersQueryHandler.cs
        ListStoreMembersResponse.cs
      IsStoreActive/
        IsStoreActiveQuery.cs
        IsStoreActiveQueryHandler.cs
        IsStoreActiveResponse.cs
      DomainEventHandlers/
        VendorSuspendedDomainEventHandler.cs
        VendorReinstatedDomainEventHandler.cs
        VendorProfileChangedDomainEventHandler.cs
        StaffInvitedDomainEventHandler.cs
    Tiers/
      RecalculateTiers/
        RecalculateTiersCommand.cs
        RecalculateTiersCommandHandler.cs
        RecalculateTiersCommandValidator.cs
      GetVendorTier/
        GetVendorTierQuery.cs
        GetVendorTierQueryHandler.cs
        GetVendorTierResponse.cs
      DomainEventHandlers/
        VendorTierChangedDomainEventHandler.cs
    IntegrationEventHandlers/  # consumers, each idempotent through the inbox
      OnOrderCompletedHandler.cs
      OnLineCancelledHandler.cs
      OnReturnCompletedHandler.cs
      OnItemMarkedDamagedHandler.cs
      OnReviewPublishedHandler.cs
    Abstractions/
      IVendorsUnitOfWork.cs
  Orbit.Modules.Vendors.Infrastructure/  # EF Core, outbox, adapters
    Persistence/
      VendorsDbContext.cs  # schema: vendors
      VendorsDbContextFactory.cs  # design-time
      Migrations/
        0001_Initial.cs
    Applications/
      VendorApplicationConfiguration.cs
      VendorApplicationRepository.cs
    Stores/
      StoreConfiguration.cs
      StoreRepository.cs
    Tiers/
      VendorMetricsConfiguration.cs
      VendorMetricsRepository.cs
    Messaging/
      VendorsConsumers.cs  # queue bindings
      VendorsOutboxConfiguration.cs
      VendorsInboxConfiguration.cs
    Jobs/  # Hangfire
      RecalculateTiersJob.cs
    VendorsModule.cs  # DI registration
    VendorsOptions.cs
  Orbit.Modules.Vendors.Presentation/  # minimal API endpoints
    VendorsEndpoints.cs  # MapGroup and policies
    Applications/
      SubmitVendorApplicationEndpoint.cs
      ApproveApplicationEndpoint.cs
      RejectApplicationEndpoint.cs
      GetApplicationEndpoint.cs
      ListPendingApplicationsEndpoint.cs
      SubmitVendorApplicationRequest.cs
      ApproveApplicationRequest.cs
      RejectApplicationRequest.cs
    Stores/
      UpdateStoreProfileEndpoint.cs
      SuspendStoreEndpoint.cs
      ReinstateStoreEndpoint.cs
      InviteStaffEndpoint.cs
      AcceptInvitationEndpoint.cs
      RemoveStaffEndpoint.cs
      GetStoreEndpoint.cs
      ListStoreMembersEndpoint.cs
      IsStoreActiveEndpoint.cs
      UpdateStoreProfileRequest.cs
      SuspendStoreRequest.cs
      ReinstateStoreRequest.cs
      InviteStaffRequest.cs
      AcceptInvitationRequest.cs
      RemoveStaffRequest.cs
    Tiers/
      RecalculateTiersEndpoint.cs
      GetVendorTierEndpoint.cs
      RecalculateTiersRequest.cs
```
