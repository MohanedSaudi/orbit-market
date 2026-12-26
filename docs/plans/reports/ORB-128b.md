# ORB-128b Completion Report — R2 Gap-Closure Mini-Sprint (10 Verified Frontend Bugs)

**Branch:** `feat/orb-124-fix-three-live-bugs`  
**Model tier:** `STANDARD`  

## Summary of Changes

1. **Storefront Return Window Closed error-code mismatch**
   - Updated `RETURN_WINDOW_CLOSED_CODE` in `web/orbit-web/apps/storefront/src/app/returns/returns.models.ts` from `'Return.WindowClosed'` to `'Return.ReturnWindowClosed'` to match backend `ReturnErrors.cs`.
   - Updated `web/orbit-web/apps/storefront/src/app/returns/return-request-page.component.spec.ts` to assert 409 `'Return.ReturnWindowClosed'` handling.

2. **Vendor Promotions localized error-code mismatches**
   - Updated `mapPricingProblemDetails` in `web/orbit-web/apps/vendor-portal/src/app/promotions/promotions.utils.ts` to match exact backend codes: `'Pricing.Promotion.PlatformSubsidyNotPermitted'`, `'Pricing.Promotion.UnauthorizedSkuScope'`, and `'Pricing.Campaign.WindowExceeded'`.
   - Updated `web/orbit-web/apps/vendor-portal/src/app/promotions/promotions-builder.component.spec.ts` to verify all three backend error codes map to their localized inline messages.

3. **Broken auth/role guard redirects (`NG04002`) in `vendor-portal` and `admin-portal`**
   - Added standalone, `OnPush`, bilingual (EN/AR RTL, logical CSS) `PortalAuthFallbackComponent` in `web/orbit-web/libs/shared/auth/src/lib/auth-access-fallback.component.ts` (exported via `libs/shared/auth/src/index.ts`, with internal workspace peer dependency `@orbit-web/shared/i18n` declared in `libs/shared/auth/package.json`).
   - Registered `provideOrbitAuth({ loginRoute: '/account/login', unauthorizedRedirectRoute: '/account' })` in `apps/vendor-portal/src/app/app.config.ts` and `apps/admin-portal/src/app/app.config.ts`.
   - Mounted `/account/login`, `/account`, and `**` wildcard fallback routes in both `apps/vendor-portal/src/app/app.routes.ts` and `apps/admin-portal/src/app/app.routes.ts`.
   - Added route/guard redirect tests in `apps/vendor-portal/src/app/app.spec.ts` and `apps/admin-portal/src/app/app.spec.ts` confirming guarded and unknown URLs never throw `NG04002`.

4. **Broken `ProductEditorComponent` routing/inputs in `vendor-portal`**
   - Enabled `withComponentInputBinding()` in `apps/vendor-portal/src/app/app.config.ts`.
   - Added `/catalog/stores/:storeId/products/new` and `/catalog/stores/:storeId/products/:productId` alongside `/catalog` in `apps/vendor-portal/src/app/catalog/catalog.routes.ts`.
   - Updated `ProductEditorComponent` (`product-editor.component.ts`, `product-editor.component.html`, `catalog.translations.ts`) to resolve `storeId` from bound input, optional `ActivatedRoute` params/queryParams, or an accessible localized manual Store ID field when opened via `/catalog`, and to block draft creation/submission with an explicit localized validation error if `storeId` is missing (never firing `POST /bff/api/v1/catalog/stores//products`).
   - Added unit tests in `product-editor.component.spec.ts` covering missing `storeId` blocking, manual entry, and `withComponentInputBinding()` route param navigation.

5. **Dead `PricingService` & empty `activePromotions` on Storefront PDP**
   - Wired `ProductDetailComponent.ngOnInit()` (`apps/storefront/src/app/catalog/product-detail.component.ts`) to call `pricingService.listPromotions({ activeOnly: true })` with non-fatal `catchError(() => of([]))` so `<orbit-listing-promo-badge>` displays applicable store promotions on PDP.
   - Added unit tests in `product-detail.component.spec.ts` covering promo badge display and non-fatal promotion fetch failure.

6. **Storefront "Add to Cart" action on PDP**
   - Injected `CartStore` into `ProductDetailComponent` (`product-detail.component.ts`, `product-detail.component.html`, `product-detail.component.css`, `catalog.translations.ts`) and added an accessible, localized (EN/AR) "Add to Cart" button for the active in-stock variant SKU calling `cartStore.addItem({ skuId, storeId, quantity: 1 })`, with loading, success (plus `/cart` link), and error feedback states, disabled when out of stock.
   - Added EN/AR and out-of-stock unit tests in `product-detail.component.spec.ts`.

7. **Checkout coupon refusal errors forwarded to `<orbit-checkout-promo-code>`**
   - Updated `CheckoutPageComponent` (`apps/storefront/src/app/checkout/checkout-page.component.ts`) to detect coupon/promotion refusal ProblemDetails (`Pricing.Coupon.*`, `Pricing.Promotion.*`, `Pricing.Campaign.*`, coupon/promo `type`, or `couponCode` validation errors) on `submit()` failure and forward them to `promoRefusalProblem`, clearing it on next submit or coupon change.
   - Added unit tests in `checkout-page.component.spec.ts`.

8. **`ProductReviewsPageComponent` reactive route params**
   - Replaced snapshot `route.snapshot.paramMap.get('productId')` in `apps/storefront/src/app/reviews/product-reviews-page.component.ts` with reactive `toSignal(this.route.paramMap, { initialValue: this.route.snapshot.paramMap })` and computed `activeProductId` so navigating between `/reviews/products/:a` and `/reviews/products/:b` reloads rating summary and reviews.
   - Added reactive `paramMap` reload test in `product-reviews-page.component.spec.ts`.

9. **3-decimal currency calculation bug in Admin Finance Dashboard**
   - Replaced hardcoded `/ 100` and 2 decimals in `formatMinorUnits()` and `buildTrialBalanceCsv()` (`apps/admin-portal/src/app/finance/admin-finance-dashboard.component.ts` and `.html`) with currency-aware minor-unit precision (`3` / `1000` for `KWD`, `BHD`, `JOD`, `OMR`, `TND`; `0` / `1` for `JPY`, `KRW`; `2` / `100` default) and passed record `currencyCode` from template bindings.
   - Added `KWD` (3-decimal) and `JPY` (0-decimal) UI and CSV tests in `admin-finance-dashboard.component.spec.ts`.

10. **Vendor Ads top-up `redirectUrl` handling**
    - Added `ORBIT_WINDOW_NAVIGATOR` injectable token (delegating to `BrowserNavigationService.navigateExternal` in real browsers while remaining jsdom-safe), URL protocol validation (`https:` / `http:` only), `pendingRedirectUrl` signal, and a localized redirect banner/link (`data-testid="topup-redirect-link"`) in `apps/vendor-portal/src/app/ads/ads-manager.component.ts`, `.html`, and `ads.translations.ts`.
    - Added unit tests in `ads-manager.component.spec.ts` verifying valid `https://` redirect handling and rejection of unsafe `javascript:` URLs.

## Invariants & Decisions

- **Angular & CSS discipline:** All components are standalone, `ChangeDetectionStrategy.OnPush`, signal-driven, and use logical CSS properties only (zero physical `left`/`right` properties).
- **100% EN/AR i18n parity:** Every new translation key in `catalog.translations.ts` (storefront and vendor-portal), `ads.translations.ts`, and `PortalAuthFallbackComponent` has both `'en'` and `'ar-EG'` entries.
- **No external packages added:** Only internal workspace peer dependency `@orbit-web/shared/i18n` was declared in `libs/shared/auth/package.json` for Nx `@nx/dependency-checks`.
- **Workspace scope respected:** Only files under `web/orbit-web/` and `docs/plans/reports/ORB-128b.md` were touched; existing uncommitted work (including ORB-128) was preserved intact.

## Changed Files

### Created
- `web/orbit-web/libs/shared/auth/src/lib/auth-access-fallback.component.ts`
- `docs/plans/reports/ORB-128b.md`

### Modified
- `web/orbit-web/libs/shared/auth/package.json`
- `web/orbit-web/libs/shared/auth/src/index.ts`
- `web/orbit-web/apps/storefront/src/app/returns/returns.models.ts`
- `web/orbit-web/apps/storefront/src/app/returns/return-request-page.component.spec.ts`
- `web/orbit-web/apps/storefront/src/app/catalog/catalog.translations.ts`
- `web/orbit-web/apps/storefront/src/app/catalog/product-detail.component.ts`
- `web/orbit-web/apps/storefront/src/app/catalog/product-detail.component.html`
- `web/orbit-web/apps/storefront/src/app/catalog/product-detail.component.css`
- `web/orbit-web/apps/storefront/src/app/catalog/product-detail.component.spec.ts`
- `web/orbit-web/apps/storefront/src/app/checkout/checkout-page.component.ts`
- `web/orbit-web/apps/storefront/src/app/checkout/checkout-page.component.spec.ts`
- `web/orbit-web/apps/storefront/src/app/reviews/product-reviews-page.component.ts`
- `web/orbit-web/apps/storefront/src/app/reviews/product-reviews-page.component.spec.ts`
- `web/orbit-web/apps/vendor-portal/src/app/app.config.ts`
- `web/orbit-web/apps/vendor-portal/src/app/app.routes.ts`
- `web/orbit-web/apps/vendor-portal/src/app/app.spec.ts`
- `web/orbit-web/apps/vendor-portal/src/app/promotions/promotions.utils.ts`
- `web/orbit-web/apps/vendor-portal/src/app/promotions/promotions-builder.component.spec.ts`
- `web/orbit-web/apps/vendor-portal/src/app/catalog/catalog.routes.ts`
- `web/orbit-web/apps/vendor-portal/src/app/catalog/catalog.translations.ts`
- `web/orbit-web/apps/vendor-portal/src/app/catalog/product-editor.component.ts`
- `web/orbit-web/apps/vendor-portal/src/app/catalog/product-editor.component.html`
- `web/orbit-web/apps/vendor-portal/src/app/catalog/product-editor.component.spec.ts`
- `web/orbit-web/apps/vendor-portal/src/app/ads/ads.translations.ts`
- `web/orbit-web/apps/vendor-portal/src/app/ads/ads-manager.component.ts`
- `web/orbit-web/apps/vendor-portal/src/app/ads/ads-manager.component.html`
- `web/orbit-web/apps/vendor-portal/src/app/ads/ads-manager.component.spec.ts`
- `web/orbit-web/apps/admin-portal/src/app/app.config.ts`
- `web/orbit-web/apps/admin-portal/src/app/app.routes.ts`
- `web/orbit-web/apps/admin-portal/src/app/app.spec.ts`
- `web/orbit-web/apps/admin-portal/src/app/finance/admin-finance-dashboard.component.ts`
- `web/orbit-web/apps/admin-portal/src/app/finance/admin-finance-dashboard.component.html`
- `web/orbit-web/apps/admin-portal/src/app/finance/admin-finance-dashboard.component.spec.ts`

## Verification Results

Run from `web/orbit-web/`:
- **Formatting (`pnpm.cmd nx format:check`):** Passed (exit code `0`).
- **Uncached Lint, Test & Production Build (`pnpm.cmd nx run-many -t lint test build --projects=storefront,vendor-portal,admin-portal,shared-auth --skip-nx-cache`):** All **15/15** targets passed (exit code `0`):
  - `shared-i18n:build:production` — passed
  - `shared-data-access:build:production` — passed
  - `shared-ui:build:production` — passed
  - `shared-auth:lint`, `shared-auth:test`, `shared-auth:build:production` — passed
  - `storefront:lint`, `storefront:test`, `storefront:build:production` — passed
  - `vendor-portal:lint`, `vendor-portal:test`, `vendor-portal:build:production` — passed
  - `admin-portal:lint`, `admin-portal:test`, `admin-portal:build:production` — passed
