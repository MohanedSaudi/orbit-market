# ORB-125b Completion Report — Orbit.Modules.Ads.Presentation & `/api/v1/ads/...` Endpoints (G-07 Part 2)

**Branch:** `feat/orb-124-fix-three-live-bugs`  
**Model tier:** `STANDARD`  

## Summary of Changes

1. **New Project `Orbit.Modules.Ads.Presentation`** (`src/Modules/Ads/Orbit.Modules.Ads.Presentation/Orbit.Modules.Ads.Presentation.csproj`, registered in `Orbit.slnx`)
   - References `Microsoft.AspNetCore.App` (`FrameworkReference`) and only `Orbit.BuildingBlocks.Presentation`, `Orbit.Modules.Ads.Application`, and `Orbit.Modules.Ads.Contracts` (no Domain or Infrastructure references).
   - Grants `InternalsVisibleTo` to `Orbit.Modules.Ads.Application.Tests`.
   - `tests/Orbit.ArchitectureTests/Orbit.ArchitectureTests.csproj` discovers `src/**/*.csproj` dynamically via `ArchitectureFixture`, so no project reference change was needed there.
   - Added `FrameworkReference` (`Microsoft.AspNetCore.App`) and `Orbit.Modules.Ads.Presentation` project reference to `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Orbit.Modules.Ads.Application.Tests.csproj`.

2. **Authorization & Claims Helper** (`src/Modules/Ads/Orbit.Modules.Ads.Presentation/AdsEndpoints.cs`)
   - Defined public `AdsPolicies` (`Authenticated = "Ads.Authenticated"`, `StoreMember = "Vendors.StoreMember"`, `AdminOnly = "Admin"`) and `AdsAuthorizationExtensions.AddAdsAuthorization(this IServiceCollection services)` registering `AdsPolicies.Authenticated`.
   - Added `internal static class AdsClaimsHelper` for claim extraction (`user_id`, `sub`, `ClaimTypes.NameIdentifier`), `Admin` role checks, `ProblemDetails` mapping via `ProblemDetailsMapper.ToProblemDetails`, and `AuthorizeStoreAccessAsync(...)` using `IVendorsApi.IsStoreMemberAsync` (when `IVendorsApi` is registered in DI, returning `403 Forbidden` with `Ads.StoreForbidden` for non-members while allowing `Admin` bypass).

3. **Minimal API Endpoints (`MapAdsEndpoints` under `/api/v1/ads`)**
   - **Public / Storefront (`AllowAnonymous`):**
     - `POST /api/v1/ads/clicks` (`Clicks/ClickEndpoints.cs`) -> dispatches `RecordClickCommand` (deriving `sessionId` from optional request field / `X-Session-Id` / `orbit_session` cookie / `sub` / `TraceIdentifier` / `Connection.Id`, `userAgent` header, and SHA-256 `ipHash`), returns `{ accepted, charged }`.
     - `GET /api/v1/ads/placements?slotCode=<string>` (`Placements/PlacementEndpoints.cs`) -> dispatches `GetActivePlacementsQuery`, returns `PlacementBookingDto[]`.
     - `GET /api/v1/ads/sponsored-slots?q=<opt>&categoryId=<opt>&maxSlots=<opt>` (`Auction/AuctionEndpoints.cs`) -> dispatches `GetSponsoredSlotsQuery`, returns `SponsoredSlotDto[]`.
   - **Authenticated Vendor (`AdsPolicies.Authenticated` + store membership enforcement on store-scoped routes):**
     - `GET /api/v1/ads/stores/{storeId:guid}/wallet` (`Wallet/WalletEndpoints.cs`) -> `GetAdWalletOverviewQuery` -> `AdWalletOverviewDto`.
     - `POST /api/v1/ads/stores/{storeId:guid}/wallet/top-ups` (`Wallet/WalletEndpoints.cs`, `.RequireIdempotencyKey()`) -> `TopUpAdWalletCommand` -> `TopUpAdWalletResult`.
     - `POST /api/v1/ads/stores/{storeId:guid}/wallet/transfers` (`Wallet/WalletEndpoints.cs`, `.RequireIdempotencyKey()`) -> `TransferFromSalesBalanceCommand` -> `TransferFromSalesBalanceResult`.
     - `GET /api/v1/ads/placement-slots` (`Placements/PlacementEndpoints.cs`) -> `GetPlacementSlotsQuery` -> `PlacementSlotDto[]`.
     - `GET /api/v1/ads/stores/{storeId:guid}/placements/calendar?slotId=<guid>&from=<iso>&to=<iso>` (`Placements/PlacementEndpoints.cs`) -> `GetPlacementCalendarQuery` -> `PlacementCalendarDto`.
     - `POST /api/v1/ads/stores/{storeId:guid}/placements/bookings` (`Placements/PlacementEndpoints.cs`, `.RequireIdempotencyKey()`) -> `BookPlacementCommand` -> `201 Created` `BookPlacementResult`.
     - `POST /api/v1/ads/stores/{storeId:guid}/placements/bookings/{bookingId:guid}/cancel` (`Placements/PlacementEndpoints.cs`) -> `CancelPlacementCommand` (`CancelledByPlatform = AdsClaimsHelper.IsAdmin(user)`) -> `CancelPlacementResult`.
     - `GET /api/v1/ads/stores/{storeId:guid}/campaigns` (`Campaigns/CampaignEndpoints.cs`) -> `GetStoreCampaignsQuery` -> `CampaignPerformanceDto[]`.
     - `POST /api/v1/ads/stores/{storeId:guid}/campaigns` (`Campaigns/CampaignEndpoints.cs`) -> `CreateCampaignCommand` -> `201 Created` `CampaignPerformanceDto`.
     - `PUT /api/v1/ads/stores/{storeId:guid}/campaigns/{campaignId:guid}/controls` (`Campaigns/CampaignEndpoints.cs`) -> `UpdateCampaignControlsCommand` -> `CampaignPerformanceDto`.
     - `POST /api/v1/ads/stores/{storeId:guid}/campaigns/{campaignId:guid}/status` (`Campaigns/CampaignEndpoints.cs`) -> `SetCampaignStatusCommand` -> `CampaignPerformanceDto`.

4. **Endpoint Integration/Host Tests** (`tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Endpoints/AdsEndpointsTests.cs`)
   - Added 6 end-to-end Minimal API endpoint tests using a live `WebApplication` test host covering `AdsPolicies`, anonymous storefront routes, authentication & `IVendorsApi` store membership (`401`/`403`/Admin bypass), idempotent wallet top-ups/transfers (`400` missing key, `Idempotency-Replayed: true`, `422` payload mismatch), placement slots/calendar/booking/cancel, campaign CRUD/controls/status, RFC 9457 `ProblemDetails` mapping, and camelCase JSON shapes.

## Invariants & Decisions

- **Campaign write response shape:** `CreateCampaignCommand`, `UpdateCampaignControlsCommand`, and `SetCampaignStatusCommand` return `CampaignDto`; `CampaignEndpoints` projects them to `CampaignPerformanceDto` (zero-initialized metrics) so all campaign endpoints return the exact contract expected by `vendor-portal/src/app/ads/ads.api.ts`.
- **Idempotency & error mapping:** Idempotent `POST` endpoints (`top-ups`, `transfers`, `bookings`) use `.RequireIdempotencyKey()` and `result.ToIdempotentProblemResult(httpContext)` from `Orbit.BuildingBlocks.Presentation.Idempotency`, ensuring `400` on missing/invalid `Idempotency-Key`, `Idempotency-Replayed: true` on replay, `422` on payload mismatch, and `409` + `Retry-After` on in-progress conflicts.
- **No out-of-scope edits:** `Orbit.Api/Program.cs` and `Orbit.Worker/Program.cs` were left untouched (deferred to `ORB-127`); existing uncommitted changes from `ORB-124`, `ORB-124b`, and `ORB-125a` were preserved.

## Changed Files

Source:
- `Orbit.slnx`
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/Orbit.Modules.Ads.Presentation.csproj` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/packages.lock.json` (new, generated by restore)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/AdsEndpoints.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/Clicks/ClickEndpoints.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/Auction/AuctionEndpoints.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/Placements/PlacementEndpoints.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/Wallet/WalletEndpoints.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Presentation/Campaigns/CampaignEndpoints.cs` (new)

Tests:
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Orbit.Modules.Ads.Application.Tests.csproj`
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/packages.lock.json` (updated by restore)
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Endpoints/AdsEndpointsTests.cs` (new)

## Verification Results

- `dotnet format --no-restore --include <new-and-changed-cs-files>` — **exit 0**
- `dotnet format --no-restore --verify-no-changes --include <new-and-changed-cs-files>` — **exit 0**
- `dotnet build src/Modules/Ads/Orbit.Modules.Ads.Presentation -warnaserror --no-restore` — **0 warnings, 0 errors**
- `dotnet build tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests -warnaserror --no-restore` — **0 warnings, 0 errors**
- `dotnet build tests/Orbit.ArchitectureTests -warnaserror --no-restore` — **0 warnings, 0 errors**
- `dotnet test tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests --no-restore --no-build` — **75/75 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Ads/Orbit.Modules.Ads.Domain.Tests --no-restore` — **54/54 passed** (0 failed, 0 skipped)
- `dotnet test tests/Orbit.ArchitectureTests --no-restore --no-build` — **10/10 passed** (0 failed, 0 skipped)
