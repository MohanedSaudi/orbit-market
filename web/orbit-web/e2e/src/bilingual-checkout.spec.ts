import { expect, test } from '@playwright/test';
import {
  assertNoCriticalOrSeriousA11yViolations,
  E2E_URLS,
  getCredentials,
  setLocaleAndAssertDirection,
  signInViaKeycloakIfConfigured,
} from './fixtures/e2e-helpers';

const SAMPLE_PHONE = '+201001234567';

test.describe('R1 Buyer Bilingual Journeys (ar-EG RTL & en LTR)', () => {
  test('renders login/register entry points and toggles ar-EG RTL <-> en LTR cleanly (US-IAM-01)', async ({
    page,
  }) => {
    await page.goto(`${E2E_URLS.storefront}/account/login`);

    await setLocaleAndAssertDirection(page, 'ar-EG');
    await expect(page.getByTestId('bff-login-button')).toBeVisible();
    await expect(page.getByTestId('bff-register-button')).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'storefront-login-ar');

    await setLocaleAndAssertDirection(page, 'en');
    await expect(page.getByTestId('bff-login-button')).toBeVisible();
    await assertNoCriticalOrSeriousA11yViolations(page, 'storefront-login-en');
  });

  test('supports Arabic and English catalog search & filters (US-CAT-02)', async ({
    page,
  }) => {
    await page.goto(`${E2E_URLS.storefront}/`);

    await setLocaleAndAssertDirection(page, 'ar-EG');
    await page.getByTestId('search-query-input').fill('هاتف');
    await page.getByTestId('search-submit').click();
    await assertNoCriticalOrSeriousA11yViolations(page, 'storefront-search-ar');

    await setLocaleAndAssertDirection(page, 'en');
    await page.getByTestId('search-query-input').fill('phone');
    await page.getByTestId('search-submit').click();
    await assertNoCriticalOrSeriousA11yViolations(page, 'storefront-search-en');
  });

  test('completes authenticated buyer cart & multi-vendor checkout in ar-EG and en (US-ORD-01)', async ({
    page,
  }) => {
    const creds = getCredentials('BUYER');
    if (!creds) {
      test.skip(
        true,
        'Requires live Aspire/Keycloak stack and E2E_BUYER_EMAIL / E2E_BUYER_PASSWORD.',
      );
      return;
    }

    await signInViaKeycloakIfConfigured(page, E2E_URLS.storefront, creds);

    for (const locale of ['ar-EG', 'en'] as const) {
      await page.goto(`${E2E_URLS.storefront}/cart`);
      await setLocaleAndAssertDirection(page, locale);

      const proceedBtn = page.getByTestId('cart-proceed-checkout');
      await expect(proceedBtn).toBeVisible();
      await proceedBtn.click();

      await expect(page).toHaveURL(/\/checkout/);
      await setLocaleAndAssertDirection(page, locale);

      await page.getByTestId('checkout-recipient').fill('Mona Hassan');
      await page.getByTestId('checkout-phone').fill(SAMPLE_PHONE);
      await page.getByTestId('checkout-line1').fill('15 Tahrir Square');
      await page.getByTestId('checkout-city').fill('Cairo');
      await page.getByTestId('checkout-governorate').fill('Cairo');
      await assertNoCriticalOrSeriousA11yViolations(
        page,
        `storefront-checkout-${locale}`,
      );

      await page.getByTestId('checkout-submit').click();
      await expect(page.getByTestId('checkout-return-success')).toBeVisible({
        timeout: 20_000,
      });
    }
  });
});
