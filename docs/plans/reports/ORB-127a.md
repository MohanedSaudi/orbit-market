# ORB-127a Completion Report — Cross-Module Event Collisions, OutboxLagMonitor, Vendors `/tier-plan` & Public Active Promotions Auth

**Branch:** `feat/orb-124-fix-three-live-bugs`  
**Model tier:** `STRONG`  

## Summary of Changes

1. **Idempotent `IntegrationEventTypeRegistry.Register` & `AddOrbitRabbitMqConsumer` Chaining**
   - Updated `IntegrationEventTypeRegistry.Register` (`src/BuildingBlocks/Orbit.BuildingBlocks.Application/Messaging/IIntegrationEventTypeRegistry.cs`) to return `this` idempotently when the same `(eventType, version)` key is already mapped to the identical CLR `Type`, while still throwing `InvalidOperationException` on real CLR type conflicts.
   - Updated `AddOrbitRabbitMqConsumer` (`src/BuildingBlocks/Orbit.BuildingBlocks.Infrastructure/Messaging/Consumer/MessagingConsumerServiceCollectionExtensions.cs`) so `configureEventTypes` is never silently discarded when `IntegrationEventTypeRegistry` is already registered (handles pre-registered singleton instance, chained factory registrations, and implementation-type descriptors).

2. **Eliminated Remaining Cross-Module Shadow CLR Payload Collisions**
   - **Identity vs Vendors (`vendors.vendor-approved`, `vendors.staff-invited`):**
     - Deleted `src/Modules/Identity/Orbit.Modules.Identity.Application/IntegrationEventHandlers/VendorIntegrationEvents.cs`.
     - Added `Orbit.Modules.Vendors.Contracts` project references to `Identity.Application`, `Identity.Infrastructure`, and `Identity.Application.Tests`.
     - Switched `OnVendorApprovedHandler`, `OnStaffInvitedHandler`, `IdentityConsumers`, and `GrantAndRevokeRoleTests` to official `Orbit.Modules.Vendors.Contracts.IntegrationEvents.*` types.
   - **Vendors & Catalog vs Reviews/Reporting (`reviews.review-published`):**
     - Added `Orbit.Modules.Reviews.Contracts` project references to `Vendors.Application`, `Vendors.Infrastructure`, `Vendors.Application.Tests`, `Catalog.Application`, `Catalog.Infrastructure`, and `Catalog.Application.Tests`.
     - Replaced both local `ReviewPublishedEventPayload` records in `Vendors` and `Catalog` `OnReviewPublishedHandler` with official `Orbit.Modules.Reviews.Contracts.IntegrationEvents.ReviewPublishedIntegrationEvent` and `ReviewEventTypes.ReviewPublished`.
     - Updated `VendorsConsumers` to register `ReviewPublishedIntegrationEvent` via `registry.Register<ReviewPublishedIntegrationEvent>(ReviewEventTypes.ReviewPublished, version: 1)`.
     - Wired Catalog's `OnReviewPublishedHandler`, `CatalogConsumers.ReviewsQueueName` (`catalog.on-reviews`, publisher `"reviews"`, routing key `ReviewEventTypes.ReviewPublished`), and `RegisterCatalogConsumedEvents` entry.
     - Updated `VendorMetricConsumersTests` and `OnReviewPublishedHandlerTests` (including consumer/queue wiring assertions).

3. **Fixed `OutboxLagMonitor` Quarantined-Row Lag Bug**
   - Added `AND quarantined_at IS NULL` to the pending outbox lag SQL query in `src/Bootstrap/Orbit.Worker/Observability/WorkerObservabilityExtensions.cs` (matching `OutboxBatchProcessor.cs:93-94`).
   - Marked `SampleAllAsync` `internal` (accessible via existing `InternalsVisibleTo("Orbit.BuildingBlocks.Infrastructure.Tests")`) for direct unit testing.

4. **Added `GET /api/v1/vendors/stores/{storeId:guid}/tier-plan` (Vendors)**
   - Added `RollingMetricsSnapshotDto`, `TierThresholdDto`, `TierGraceWarningDto`, `CommissionBreakdownDto`, and `VendorTierPlanDto` in `Orbit.Modules.Vendors.Contracts/Dtos/TiersDto.cs` matching `VendorTierPlanResponse` in `web/orbit-web/apps/vendor-portal/src/app/tier-plan/tier-plan.models.ts`.
   - Added `GlobalFloorRate` (`0.03m`) and `DefaultCategoryBaseRate` (`0.10m`) defaults to `VendorsPlanOptions` matching `Payments`' `CommissionPolicy` and frontend defaults.
   - Added `IVendorTierPlanReadRepository` + `VendorTierPlanState` in `Application/Abstractions/`, `GetVendorTierPlanQuery` (+ validator + handler reusing `RollingMetricsSnapshot.Create` and `TierPolicy.Default`) in `Application/Tiers/GetVendorTierPlan/`, `DapperVendorTierPlanReadRepository` (single parameterized SQL query, private `TierPlanRow` with `DateTimeOffset?` properties) in `Infrastructure/Tiers/`, registered in `VendorsModule.cs`.
   - Added `GetVendorTierPlanEndpoint` (`GET /stores/{storeId:guid}/tier-plan`, `VendorsPolicies.StoreMember`, matching `GetStoreEndpoint`) and mapped it in `VendorsEndpoints.cs`.

5. **Fixed Public Storefront Promo Badges 401 (Pricing)**
   - Added `PricingPolicies.PublicRead` (`"Pricing.PublicRead"`) in `PricingEndpoints.cs` and registered it in `PricingAuthorization.cs` with `policy.RequireAssertion(_ => true)` (matching `CatalogPolicies.PublicRead` so every endpoint retains `IAuthorizeData` metadata and `ModuleWiringTests` stays green).
   - Updated `GET /api/v1/pricing/promotions` in `PromotionEndpoints.cs` to use `PricingPolicies.PublicRead`, allowing anonymous callers only when `activeOnly` is `true` (or omitted, defaulting to `true`) and returning `401 Unauthorized` `ProblemDetails` when an unauthenticated caller passes `activeOnly=false`.

## Invariants & Decisions

- **Real CLR type conflict detection preserved:** `IntegrationEventTypeRegistry.Register` returns `this` only when `existing == payloadType`; registering a different CLR type under the same `(eventType, version)` still throws `InvalidOperationException`. `VendorsConsumers` also registers `ReviewPublishedIntegrationEvent` via `registry.Register` (rather than `RegisterIfAbsent`) so a mismatch fails fast.
- **No `AllowAnonymous` bypass:** Using `PricingPolicies.PublicRead` matches `CatalogPolicies.PublicRead`, satisfies `IAuthorizeData` metadata checks in `ModuleWiringTests`, and enforces `401` on `activeOnly=false` for unauthenticated callers.
- **Vendors `/tier-plan` contract parity:** Maps `SubscriptionPlan.Basic` -> `"Free"` and `SubscriptionPlan.Pro` -> `"Pro"` to match `VendorPlan = 'Free' | 'Pro'` in `tier-plan.models.ts`; returns Bronze + empty 90-day rolling snapshot + Free plan defaults when a store exists without `vendor_metrics` or `plan_subscriptions` rows, and `404` when the store does not exist.
- **Out-of-scope untouched:** `Orbit.Api/Program.cs`, `Orbit.Worker/Program.cs`, applied migrations, and NuGet packages (`Directory.Packages.props`) were not modified; existing uncommitted changes from `ORB-124`–`ORB-126` were preserved.

## Changed Files

### Modified
- `src/BuildingBlocks/Orbit.BuildingBlocks.Application/Messaging/IIntegrationEventTypeRegistry.cs`
- `src/BuildingBlocks/Orbit.BuildingBlocks.Infrastructure/Messaging/Consumer/MessagingConsumerServiceCollectionExtensions.cs`
- `src/Bootstrap/Orbit.Worker/Observability/WorkerObservabilityExtensions.cs`
- `src/Modules/Identity/Orbit.Modules.Identity.Application/Orbit.Modules.Identity.Application.csproj`
- `src/Modules/Identity/Orbit.Modules.Identity.Application/IntegrationEventHandlers/OnVendorApprovedHandler.cs`
- `src/Modules/Identity/Orbit.Modules.Identity.Application/IntegrationEventHandlers/OnStaffInvitedHandler.cs`
- `src/Modules/Identity/Orbit.Modules.Identity.Infrastructure/Orbit.Modules.Identity.Infrastructure.csproj`
- `src/Modules/Identity/Orbit.Modules.Identity.Infrastructure/Messaging/IdentityConsumers.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Contracts/Dtos/TiersDto.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Application/Orbit.Modules.Vendors.Application.csproj`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Application/Plans/VendorsPlanOptions.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Application/IntegrationEventHandlers/OnReviewPublishedHandler.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Infrastructure/Orbit.Modules.Vendors.Infrastructure.csproj`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Infrastructure/Messaging/VendorsConsumers.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Infrastructure/VendorsModule.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Presentation/VendorsEndpoints.cs`
- `src/Modules/Catalog/Orbit.Modules.Catalog.Application/Orbit.Modules.Catalog.Application.csproj`
- `src/Modules/Catalog/Orbit.Modules.Catalog.Application/IntegrationEventHandlers/OnReviewPublishedHandler.cs`
- `src/Modules/Catalog/Orbit.Modules.Catalog.Infrastructure/Orbit.Modules.Catalog.Infrastructure.csproj`
- `src/Modules/Catalog/Orbit.Modules.Catalog.Infrastructure/Messaging/CatalogConsumers.cs`
- `src/Modules/Pricing/Orbit.Modules.Pricing.Presentation/PricingEndpoints.cs`
- `src/Modules/Pricing/Orbit.Modules.Pricing.Presentation/PricingAuthorization.cs`
- `src/Modules/Pricing/Orbit.Modules.Pricing.Presentation/Promotions/PromotionEndpoints.cs`
- `tests/Orbit.BuildingBlocks.Infrastructure.Tests/Orbit.BuildingBlocks.Infrastructure.Tests.csproj` (added `Ads.Infrastructure` + `Fulfillment.Infrastructure` project refs for the 12-module shared registry test)
- `tests/Orbit.BuildingBlocks.Infrastructure.Tests/Messaging/Consumer/IntegrationEventTypeRegistryTests.cs`
- `tests/Modules/Identity/Orbit.Modules.Identity.Application.Tests/Orbit.Modules.Identity.Application.Tests.csproj`
- `tests/Modules/Identity/Orbit.Modules.Identity.Application.Tests/Roles/GrantAndRevokeRoleTests.cs`
- `tests/Modules/Vendors/Orbit.Modules.Vendors.Application.Tests/Orbit.Modules.Vendors.Application.Tests.csproj`
- `tests/Modules/Vendors/Orbit.Modules.Vendors.Application.Tests/TestDoubles/VendorsApplicationTestDoubles.cs`
- `tests/Modules/Vendors/Orbit.Modules.Vendors.Application.Tests/Tiers/VendorMetricConsumersTests.cs`
- `tests/Modules/Catalog/Orbit.Modules.Catalog.Application.Tests/Orbit.Modules.Catalog.Application.Tests.csproj`
- `tests/Modules/Catalog/Orbit.Modules.Catalog.Application.Tests/IntegrationEventHandlers/OnReviewPublishedHandlerTests.cs`
- Affected `packages.lock.json` files regenerated by `dotnet restore` (because `<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>` is enabled in `Directory.Build.props`).

### Deleted
- `src/Modules/Identity/Orbit.Modules.Identity.Application/IntegrationEventHandlers/VendorIntegrationEvents.cs`

### Created
- `src/Modules/Vendors/Orbit.Modules.Vendors.Application/Abstractions/IVendorTierPlanReadRepository.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Application/Tiers/GetVendorTierPlan/GetVendorTierPlanQuery.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Infrastructure/Tiers/DapperVendorTierPlanReadRepository.cs`
- `src/Modules/Vendors/Orbit.Modules.Vendors.Presentation/Plans/GetVendorTierPlanEndpoint.cs`
- `tests/Orbit.BuildingBlocks.Infrastructure.Tests/Observability/OutboxLagMonitorTests.cs`
- `tests/Modules/Vendors/Orbit.Modules.Vendors.Application.Tests/Tiers/GetVendorTierPlanTests.cs`
- `tests/Modules/Pricing/Orbit.Modules.Pricing.Application.Tests/Promotions/PromotionEndpointsAuthTests.cs`
- `docs/plans/reports/ORB-127a.md`

## Verification Results

- **Formatting (`dotnet format Orbit.slnx --no-restore --include <29 touched/new .cs files>` + `--verify-no-changes`):** **exit 0** (and `GetVendorTierPlanTests.cs` re-verified with `--verify-no-changes` after fixing `Store.CreateFromApproval`).
- **Builds (`--no-restore -warnaserror`):**
  - `Orbit.BuildingBlocks.Infrastructure.Tests` — **0 warnings, 0 errors**
  - `Orbit.Modules.Identity.Application.Tests` — **0 warnings, 0 errors**
  - `Orbit.Modules.Vendors.Application.Tests` — **0 warnings, 0 errors**
  - `Orbit.Modules.Catalog.Application.Tests` — **0 warnings, 0 errors**
  - `Orbit.Modules.Pricing.Application.Tests` — **0 warnings, 0 errors**
  - `Orbit.SecurityTests` — **0 warnings, 0 errors**
  - `Orbit.ArchitectureTests` — **0 warnings, 0 errors**
- **Tests (351 passed, 0 failed, 0 skipped):**
  - `Orbit.BuildingBlocks.Infrastructure.Tests --filter "Category!=Integration"` — **78/78 passed** (includes idempotent/conflicting `IntegrationEventTypeRegistry`, chained/pre-registered `AddOrbitRabbitMqConsumer`, 12-module shared registry zero-collision test, and `OutboxLagMonitorTests`)
  - `Orbit.Modules.Identity.Application.Tests --filter "Category!=Integration"` — **69/69 passed**
  - `Orbit.Modules.Vendors.Application.Tests --filter "Category!=Integration"` — **32/32 passed** (includes `GetVendorTierPlanTests` and updated `VendorMetricConsumersTests`)
  - `Orbit.Modules.Catalog.Application.Tests --filter "Category!=Integration"` — **67/67 passed** (includes `AddCatalogConsumers_WiresReviewsQueueAndOfficialReviewPublishedContract`)
  - `Orbit.Modules.Pricing.Application.Tests --filter "Category!=Integration"` — **36/36 passed** (includes `PromotionEndpointsAuthTests` and `ModuleWiringTests`)
  - `Orbit.SecurityTests --filter "Category!=Integration"` — **59/59 passed**
  - `Orbit.ArchitectureTests` — **10/10 passed**
