import { expect, test } from '@playwright/test';
import {
  assertNoCriticalOrSeriousA11yViolations,
  E2E_URLS,
  getCredentials,
  setLocaleAndAssertDirection,
  signInViaKeycloakIfConfigured,
} from './fixtures/e2e-helpers';

test.describe('R1 Vendor Publish, Fulfillment & Admin Moderation/Finance', () => {
  test('renders vendor onboarding and catalog publish UI in ar-EG RTL & en LTR (US-CAT-01)', async ({
    page,
  }) => {
    await page.goto(`${E2E_URLS.vendorPortal}/catalog`);

    await setLocaleAndAssertDirection(page, 'ar-EG');
    await expect(page.getByTestId('title-ar-input')).toBeVisible();
    await expect(page.getByTestId('title-en-input')).toBeVisible();
    await expect(page.getByTestId('submit-product-btn')).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'vendor-catalog-ar');

    await setLocaleAndAssertDirection(page, 'en');
    await expect(page.getByTestId('submit-product-btn')).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'vendor-catalog-en');
  });

  test('publishes bilingual product and fulfills confirmed vendor order (US-CAT-01, US-ORD-03)', async ({
    page,
  }) => {
    const creds = getCredentials('VENDOR');
    if (!creds) {
      test.skip(
        true,
        'Requires live Aspire/Keycloak stack and E2E_VENDOR_EMAIL / E2E_VENDOR_PASSWORD.',
      );
      return;
    }

    await signInViaKeycloakIfConfigured(page, E2E_URLS.vendorPortal, creds);

    await page.goto(`${E2E_URLS.vendorPortal}/catalog`);
    await setLocaleAndAssertDirection(page, 'ar-EG');
    await page.getByTestId('title-ar-input').fill('سماعة لاسلكية');
    await page.getByTestId('title-en-input').fill('Wireless Headphones');
    await page.getByTestId('slug-input').fill(`headphones-${Date.now()}`);
    await page.getByTestId('add-variant-btn').click();
    await page.getByTestId('variant-sku-0').fill(`SKU-${Date.now()}`);
    await page.getByTestId('submit-product-btn').click();
    await expect(page.getByTestId('product-form-status')).toBeVisible();

    await page.goto(`${E2E_URLS.vendorPortal}/orders`);
    await setLocaleAndAssertDirection(page, 'en');
    await expect(page.getByTestId('pick-group').first()).toBeVisible();
    await page.getByTestId('pack-order-btn').first().click();
    await page.getByTestId('carrier-code-input').fill('BOSTA');
    await page.getByTestId('create-shipment-btn').click();
    await expect(page.getByTestId('shipment-created-banner')).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'vendor-orders-en');
  });

  test('loads admin moderation and finance views cleanly (US-VEN-02, US-RPT-02)', async ({
    page,
  }) => {
    await page.goto(`${E2E_URLS.adminPortal}/moderation`);
    await setLocaleAndAssertDirection(page, 'en');
    await expect(page.getByTestId('load-products-form')).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'admin-moderation-en');

    const adminCreds = getCredentials('ADMIN');
    if (!adminCreds) {
      test.skip(
        true,
        'Admin finance (/finance) is role-guarded; set E2E_ADMIN_EMAIL / E2E_ADMIN_PASSWORD for full finance check.',
      );
      return;
    }

    await signInViaKeycloakIfConfigured(page, E2E_URLS.adminPortal, adminCreds);
    await page.goto(`${E2E_URLS.adminPortal}/finance`);
    await setLocaleAndAssertDirection(page, 'en');
    await expect(page.locator('.finance-card').first()).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'admin-finance-en');
  });
});
