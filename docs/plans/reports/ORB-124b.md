# ORB-124b Completion Report — Solution-Wide Backend Live Bug Fixes

**Branch:** `feat/orb-124-fix-three-live-bugs`  
**Model tier:** `STANDARD`  

## Summary of Changes

1. **Dapper Positional Record `DateTimeOffset` Materialization (G-03 twins)**
   - **`src/Modules/Pricing/Orbit.Modules.Pricing.Infrastructure/Promotions/DapperPricingReadStore.cs`**:
     - Replaced direct `PlatformCampaignDto` query in `ListPlatformCampaignsAsync` with private `PlatformCampaignRow` (`init` properties + `ToDto()`).
     - Replaced direct `CouponDto` queries in `GetCouponByIdAsync` and `ListCouponsAsync` with private `CouponRow` (`init` properties + `ToDto()`).
   - **`src/Modules/Payments/Orbit.Modules.Payments.Infrastructure/Disputes/DapperDisputeReadRepository.cs`**:
     - Replaced direct `ChargebackEvidenceDto` read in `GetChargebackAsync` with private `ChargebackEvidenceRow` (`init` properties + `ToDto()`).
     - Replaced direct `SupportRefundAuditEntryDto` read in `GetSupportRefundAsync` with private `SupportRefundAuditEntryRow` (`init` properties + `ToDto()`).
   - Avoids runtime `InvalidOperationException` when Npgsql returns UTC `DateTime` for `timestamptz` columns and Dapper materializes positional records with `DateTimeOffset` constructor parameters.

2. **CheckoutSagaCompensation Reservation Error-Code Mismatch (G-01 twin)**
   - **`src/Modules/Ordering/Orbit.Modules.Ordering.Application/Checkout/CheckoutSagaCompensation.cs`**:
     - Updated `IdempotentReservationErrorCodes` to match `ReservationErrors` in `Orbit.Modules.Inventory.Domain`: `"Inventory.Reservation.NotFound"`, `"Inventory.Reservation.AlreadyReleased"`, and `"Inventory.Reservation.AlreadyExpired"` (removing non-existent `"Inventory.InvalidReservationStatus"` and un-dotted code names).

3. **Missing `Inventory.Authenticated` Authorization Policy**
   - **`src/Modules/Inventory/Orbit.Modules.Inventory.Presentation/InventoryAuthorization.cs`** (new):
     - Added `InventoryAuthorizationExtensions.AddInventoryAuthorization(this IServiceCollection services)` registering `InventoryPolicies.Authenticated` (`"Inventory.Authenticated"`) with `RequireAuthenticatedUser()`, matching `PricingAuthorizationExtensions` and `FulfillmentAuthorizationExtensions` conventions.

## Invariants & Decisions

- No custom global Dapper `TypeHandler` was added; private `*Row` classes with `init` properties + `ToDto()` match the existing `PromotionRow`, `ChargebackRow`, and `DamagedStockRow` pattern.
- `AddInventoryAuthorization()` registers `InventoryPolicies.Authenticated` only; `InventoryPolicies.StoreMember` (`"Vendors.StoreMember"`) and `InventoryPolicies.AdminOnly` (`"Admin"`) remain owned by Vendors and Identity.
- Existing uncommitted ORB-124 changes on `feat/orb-124-fix-three-live-bugs` were preserved untouched.

## Changed Files

Source:
- `src/Modules/Pricing/Orbit.Modules.Pricing.Infrastructure/Promotions/DapperPricingReadStore.cs`
- `src/Modules/Payments/Orbit.Modules.Payments.Infrastructure/Disputes/DapperDisputeReadRepository.cs`
- `src/Modules/Ordering/Orbit.Modules.Ordering.Application/Checkout/CheckoutSagaCompensation.cs`
- `src/Modules/Inventory/Orbit.Modules.Inventory.Presentation/InventoryAuthorization.cs` (new)

Tests:
- `tests/Modules/Pricing/Orbit.Modules.Pricing.Application.Tests/Promotions/DapperPricingReadStoreTests.cs` (new)
- `tests/Modules/Payments/Orbit.Modules.Payments.IntegrationTests/Disputes/DapperDisputeReadRepositoryTests.cs` (new)
- `tests/Modules/Ordering/Orbit.Modules.Ordering.Application.Tests/OrderingTestDoubles.cs`
- `tests/Modules/Ordering/Orbit.Modules.Ordering.Application.Tests/CheckoutSagaHandlerTests.cs`
- `tests/Modules/Inventory/Orbit.Modules.Inventory.Application.Tests/InventoryAuthorizationTests.cs` (new)

## Verification Results

### Red-phase (regression tests run before source fixes)
- **Pricing (`DapperPricingReadStoreTests`):** 3/3 failed with `System.InvalidOperationException` expecting `System.DateTime` in positional constructor for `PlatformCampaignDto` and `CouponDto`.
- **Payments (`DapperDisputeReadRepositoryTests`):** 2/2 failed with `System.InvalidOperationException` expecting `System.DateTime` in positional constructor for `ChargebackEvidenceDto` and `SupportRefundAuditEntryDto`.
- **Ordering (`CheckoutSagaHandlerTests.OnPaymentFailed_WhenReleaseReturnsIdempotentInventoryError_TreatsAsIdempotent`):** 3/3 theory cases failed with `System.InvalidOperationException: Inventory rejected release of reservation ...` for `"Inventory.Reservation.NotFound"`, `"Inventory.Reservation.AlreadyReleased"`, and `"Inventory.Reservation.AlreadyExpired"`.
- **Inventory (`InventoryAuthorizationTests`):** Failed to compile with `CS1061: 'ServiceCollection' does not contain a definition for 'AddInventoryAuthorization'`.

### Green-phase (after source fixes)
- `dotnet format --verify-no-changes --no-restore` — **Passed** (exit code 0)
- `dotnet build -warnaserror --no-restore` — **Passed** (0 warnings, 0 errors)
- `dotnet test tests/Modules/Ordering/Orbit.Modules.Ordering.Application.Tests --no-build` — **60/60 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Pricing/Orbit.Modules.Pricing.Application.Tests --no-build` — **32/32 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Payments/Orbit.Modules.Payments.Domain.Tests --no-build` — **75/75 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Payments/Orbit.Modules.Payments.IntegrationTests --filter "Category!=Integration" --no-build` — **96/96 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Inventory/Orbit.Modules.Inventory.Application.Tests --no-build` — **57/57 passed** (0 failed, 0 skipped)
- `dotnet test tests/Orbit.ArchitectureTests --no-build` — **10/10 passed** (0 failed, 0 skipped)

### Notes
- Integration tests requiring Docker/PostgreSQL (`Category=Integration`) were not run in this unit-scoped batch; Dapper `DateTime` -> `DateTimeOffset` materialization was verified directly via fake `DbConnection`/`DbDataReader` returning `DateTime` (`DateTimeKind.Utc`).
