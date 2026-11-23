# Frontend rules (Angular workspace)

ASSUMPTION: pnpm and Nx. Confirm in Phase 0 and update this file.

## Structure
web/orbit-web with apps storefront, vendor-portal, admin-portal and libs: shared (ui, auth, http, i18n, util) and one group per domain (catalog, ordering, payments, identity, vendors, reporting), each with feature, data-access and ui libs. Folders are by feature.

## Rules
- Standalone components, signals, OnPush change detection, zoneless where supported.
- State in signal stores or signal-based services inside the data-access lib of the feature.
- All HTTP goes through data-access libs and the BFF. Tokens never reach the browser. Interceptors in shared/http and shared/auth add the CSRF header, the Idempotency-Key for unsafe commands and the correlation id, and map ProblemDetails to form errors. A 401 with a step-up hint triggers re-authentication.
- Arabic (RTL) and English from day one: logical CSS properties, no hard-coded text, translation files in shared/i18n.
- Accessibility: WCAG 2.2 AA, keyboard navigation, labelled forms, focus management.
- No business rules in components. Validation shown to the user mirrors the server rules but the server decides.
- Lazy-loaded routes per feature. Strict TypeScript. No any.

## Commands
- Lint, test and build changed projects: pnpm nx affected -t lint test build
- Formatting: pnpm nx format:check
- End to end: Playwright journeys in the e2e project (register and MFA, vendor publish, checkout, payout approval)

## Testing
Component tests for every component with logic, service tests for stores and interceptors, Playwright for the critical journeys.
