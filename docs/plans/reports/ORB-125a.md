# ORB-125a Completion Report — AdsApi, DapperAdsReadStore & Missing Ads Application Use Cases (G-07 Part 1)

**Branch:** `feat/orb-124-fix-three-live-bugs`  
**Model tier:** `STRONG`  

## Summary of Changes

1. **Concrete `AdsApi : IAdsApi`** (`src/Modules/Ads/Orbit.Modules.Ads.Application/PublicApi/AdsApi.cs`, registered scoped in `AdsModule.cs`)
   - Implements all four `IAdsApi` methods: `GetAdWalletAsync`, `GetActivePlacementsAsync`, `GetCampaignAsync`, and `GetSponsoredSlotsAsync`.
   - `GetSponsoredSlotsAsync` loads eligible active candidates from `IAdsReadStore`, filters to a single currency matching the first valid candidate and skips campaigns without a valid product ID, runs `AuctionEngine` with `IClickTokenSigner` and `TimeProvider` (15-minute token TTL, neutral baseline `QualityScore = 0.50m`), and returns signed `SponsoredSlotDto` entries.
   - `GetActivePlacementsAsync` normalizes `slotCode` and returns active placements via `IAdsReadStore`.
   - Guards `Guid.Empty` for wallet/campaign lookups, blank `slotCode`, and non-positive `MaxSlots`.
   - Adds ActivitySource spans, `AdsTelemetry.SponsoredSlotsServed` counter, and structured `LoggerMessage` warnings on auction failure.

2. **`IAdsReadStore` & `DapperAdsReadStore`** (`src/Modules/Ads/Orbit.Modules.Ads.Application/Abstractions/IAdsReadStore.cs`, `src/Modules/Ads/Orbit.Modules.Ads.Infrastructure/Persistence/DapperAdsReadStore.cs`, registered scoped in `AdsModule.cs`)
   - Queries strictly within the `ads` PostgreSQL schema (`ads.campaigns`, `ads.ad_wallets`, `ads.wallet_entries`, `ads.placement_slots`, `ads.placement_bookings`, `ads.ad_clicks`) using parameterized SQL only.
   - Uses private sealed `*Row` classes with `init` properties and `ToDto()` / `ToRecord()` mappers (never querying positional records with `DateTimeOffset` directly with Dapper).
   - Implements 8 read operations:
     - `GetActiveAuctionCandidatesAsync` (joins `ads.campaigns` + `ads.ad_wallets`; filters `status = 'Active'`, matching `daily_budget_date`, remaining daily budget, positive wallet balance, matching currency, optional schedule window, optional `categoryId` via `jsonb_exists`, and optional normalized `query` against `targeting_keywords`; parses `targeting_product_ids` safely).
     - `GetActivePlacementsAsync` (joins `ads.placement_bookings` + `ads.placement_slots`; case-insensitive `slotCode`, active slot, blocking status in `('Booked', 'Active')` and inside `[starts_at, ends_at)`, projecting in-window `'Booked'` rows as `'Active'` so `Catalog`'s `AdsGateway` serves booked banners without mutating state on read).
     - `GetPlacementSlotsAsync` (supports `activeOnly` filter).
     - `GetPlacementCalendarAsync` (blocking bookings overlapping `[from, to)` for a slot, preserving raw DB `status`).
     - `GetWalletByStoreIdAsync` and `GetRecentWalletEntriesAsync` (limit clamped `1..200`, ordered newest first).
     - `GetCampaignByIdAsync` and `GetStoreCampaignsAsync` (left-joins aggregated valid `ads.ad_clicks` for `clicks` and `spendMinorUnits`; `impressions`, `conversions`, and `revenueMinorUnits` return `0`).
   - Reuses the existing `AdsIdempotencyConnectionFactory.Inner` `IDbConnectionFactory` inside `AdsModule.cs` so no extra connection pool is created and `AdsModuleRegistrationSanityTests` continues passing.

3. **Contracts DTO Additions (non-breaking) & Visibility**
   - Added `CampaignPerformanceDto` to `CampaignsDto.cs` (matches `vendor-portal/src/app/ads/ads.models.ts`).
   - Added `PlacementCalendarDto` to `PlacementsDto.cs` (matches `PlacementCalendarResponse`).
   - Added `AdWalletOverviewDto` to `WalletDto.cs` (matches `AdWalletOverviewResponse`).
   - Added `<InternalsVisibleTo Include="Orbit.Modules.Ads.Presentation" />` in `Orbit.Modules.Ads.Application.csproj` for ORB-125b.

4. **Missing Ads Application Queries & Campaign Commands**
   - **Queries:**
     - `Auction/GetSponsoredSlots` (`GetSponsoredSlotsQuery`, handler, validator)
     - `Placements/GetActivePlacements` (`GetActivePlacementsQuery`, handler, validator)
     - `Placements/GetPlacementSlots` (`GetPlacementSlotsQuery`, handler)
     - `Placements/GetPlacementCalendar` (`GetPlacementCalendarQuery`, handler, validator)
     - `Wallet/GetAdWalletOverview` (`GetAdWalletOverviewQuery`, handler, validator)
     - `Campaigns/GetStoreCampaigns` (`GetStoreCampaignsQuery`, handler, validator)
   - **Commands:**
     - `Campaigns/CreateCampaign` (`CreateCampaignCommand`, handler, validator; checks `IVendorsApi.IsStoreActiveAsync`, creates `Draft` campaign via `Campaign.Create`)
     - `Campaigns/UpdateCampaignControls` (`UpdateCampaignControlsCommand`, handler, validator; enforces store ownership, checks `dailyBudgetLimit >= spentToday`, orders bid/budget updates so raising or lowering both never trips mid-step `BidExceedsDailyBudget`)
     - `Campaigns/SetCampaignStatus` (`SetCampaignStatusCommand`, handler, validator; enforces store ownership, supports `Active` via `Activate`/`Resume` and `Paused` via `Pause`)
   - Added `CampaignErrors.StoreNotActive`, `CampaignDtoMapper`, and campaign telemetry counters/log messages in `AdsTelemetry.cs`.

## Invariants & Decisions

- **Schema name:** Actual PostgreSQL schema in `AdsDbContext.SchemaName` is `ads` (all queries strictly target `ads.*` tables).
- **Quality score baseline:** No quality score persistence table exists yet in the `ads` schema; `AdsApi` uses a neutral `0.50m` baseline via `QualityScore.Create(0.50m)` so bids rank deterministically and tie-break by `CampaignId`.
- **Multi-currency auction safety:** `RankingPolicy.Rank` requires a single currency across candidates; `AdsApi` filters candidates to the first eligible candidate's currency so one foreign-currency campaign cannot fail the whole auction.
- **Active banner status projection:** `PlacementBooking.Book` persists `status = 'Booked'` and no background job transitions `'Booked'` to `'Active'`. `GetActivePlacementsAsync` projects in-window `'Booked'` rows as `'Active'` so `Catalog.Infrastructure.Gateways.AdsGateway` (which checks `Status == "Active"`) renders active banners. `GetPlacementCalendarAsync` retains raw DB statuses.
- **No out-of-scope edits:** `Orbit.Api/Program.cs`, `Orbit.Worker/Program.cs`, and `Ads.Presentation` were intentionally left untouched for ORB-125b. Existing uncommitted ORB-124/ORB-124b changes were preserved.

## Changed Files

Source:
- `src/Modules/Ads/Orbit.Modules.Ads.Contracts/Dtos/CampaignsDto.cs`
- `src/Modules/Ads/Orbit.Modules.Ads.Contracts/Dtos/PlacementsDto.cs`
- `src/Modules/Ads/Orbit.Modules.Ads.Contracts/Dtos/WalletDto.cs`
- `src/Modules/Ads/Orbit.Modules.Ads.Domain/Campaigns/CampaignErrors.cs`
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Orbit.Modules.Ads.Application.csproj`
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Abstractions/AdsTelemetry.cs`
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Abstractions/IAdsReadStore.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/PublicApi/AdsApi.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Auction/GetSponsoredSlots/GetSponsoredSlotsQuery{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Placements/GetActivePlacements/GetActivePlacementsQuery{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Placements/GetPlacementSlots/GetPlacementSlotsQuery{,Handler}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Placements/GetPlacementCalendar/GetPlacementCalendarQuery{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Wallet/GetAdWalletOverview/GetAdWalletOverviewQuery{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Campaigns/CampaignDtoMapper.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Campaigns/GetStoreCampaigns/GetStoreCampaignsQuery{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Campaigns/CreateCampaign/CreateCampaignCommand{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Campaigns/UpdateCampaignControls/UpdateCampaignControlsCommand{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Application/Campaigns/SetCampaignStatus/SetCampaignStatusCommand{,Handler,Validator}.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Infrastructure/Persistence/DapperAdsReadStore.cs` (new)
- `src/Modules/Ads/Orbit.Modules.Ads.Infrastructure/AdsModule.cs`

Tests:
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/TestDoubles.cs` (added `InMemoryCampaignRepository`, `FakeAdsReadStore`)
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/PublicApi/AdsApiTests.cs` (new)
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Campaigns/CampaignUseCaseTests.cs` (new)
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Queries/AdsQueryUseCaseTests.cs` (new)
- `tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests/Persistence/DapperAdsReadStoreTests.cs` (new)

## Verification Results

- Initial build caught `Error.Description` (vs `.Message`) in `AdsApi.cs` and `CA1873` in `SetCampaignStatusCommandHandler.cs`; both fixed cleanly.
- `dotnet format --no-restore --include <touched-and-new-files>` — **exit 0**
- `dotnet format --no-restore --verify-no-changes --include <touched-and-new-files>` — **exit 0**
- `dotnet build tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests -warnaserror --no-restore` — **0 warnings, 0 errors**
- `dotnet build tests/Modules/Ads/Orbit.Modules.Ads.IntegrationTests -warnaserror --no-restore` — **0 warnings, 0 errors**
- `dotnet test tests/Modules/Ads/Orbit.Modules.Ads.Domain.Tests --no-restore` — **54/54 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Ads/Orbit.Modules.Ads.Application.Tests --no-restore --no-build` — **69/69 passed** (0 failed, 0 skipped)
- `dotnet test tests/Modules/Ads/Orbit.Modules.Ads.IntegrationTests --no-restore --no-build --filter "Category!=Integration"` — **1/1 passed** (`AdsModuleRegistrationSanityTests`)
- `dotnet test tests/Orbit.ArchitectureTests --no-restore` — **10/10 passed** (0 failed, 0 skipped)

## Follow-up for ORB-125b

- Create `Orbit.Modules.Ads.Presentation` (referencing `Orbit.Modules.Ads.Application` which now has `InternalsVisibleTo`) with Minimal API endpoints for sponsored slots, active placements, placement slots, placement calendar, wallet overview, and campaign CRUD/status endpoints matching `storefront` and `vendor-portal` routes.
- Wire `Ads.Presentation` into `Orbit.Api/Program.cs` (and any needed worker wiring in `Orbit.Worker/Program.cs`).
- Note: `DapperAdsReadStore` queries `ads.*` tables against PostgreSQL; unit tests verified row materialization with a fake `DbDataReader` returning UTC `DateTime` for `timestamptz` columns and `DateOnly` for `daily_budget_date`. End-to-end PostgreSQL SQL execution of the new `DapperAdsReadStore` queries should be covered in live/integration tests once ORB-125b lands.
