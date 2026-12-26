import { expect, Page, test } from '@playwright/test';
import { E2E_URLS, LocaleCode, UserRoleKey } from '../src/fixtures/e2e-helpers';
import { approverCreds, checkA11y, id, initR2, openR2 } from './r2-helpers';

const LOCS: readonly LocaleCode[] = ['ar-EG', 'en'];
const { storefront: SF, vendorPortal: VP, adminPortal: AP } = E2E_URLS;
const tid = (p: Page, t: string) => p.getByTestId(t);
const TARGETS: readonly [string, string, string, UserRoleKey][] = [
  ['storefront', SF, '/returns', 'BUYER'],
  ['storefront', SF, `/reviews/products/${id(2)}`, 'BUYER'],
  ['vendor', VP, '/promotions', 'VENDOR'],
  ['vendor', VP, '/returns', 'VENDOR'],
  ['vendor', VP, '/tier-plan', 'VENDOR'],
  ['vendor', VP, '/ads', 'VENDOR'],
  ['admin', AP, '/finance/payouts', 'ADMIN'],
  ['admin', AP, '/moderation/reviews', 'ADMIN'],
  ['admin', AP, '/support', 'ADMIN'],
];

test.describe('R2 WCAG 2.2 AA & RTL/LTR Accessibility Matrix', () => {
  for (const [portal, base, path, role] of TARGETS) {
    for (const loc of LOCS) {
      test(`${portal} ${path} [${loc}] passes WCAG 2.2 AA`, async ({
        page,
      }) => {
        await openR2(page, base, path, role, loc);
        await page.keyboard.press('Tab');
        await expect(page.locator(':focus')).toBeVisible();
        await expect(page.locator('main')).toHaveCount(1);
        await checkA11y(page, loc, `r2:${portal}:${path}:${loc}`);
      });
    }
  }
});

test.describe('R2 Full Portal Regression (AR RTL & EN LTR)', () => {
  test('promotions & checkout coupons (US-PRC-04)', async ({ page }) => {
    await openR2(page, VP, '/promotions', 'VENDOR', 'ar-EG');
    for (const loc of LOCS) {
      await expect(page.locator('#promotions-store-id')).toBeVisible();
      await checkA11y(page, loc, `r2-promo-${loc}`);
    }
    await openR2(page, SF, '/checkout', 'BUYER', 'ar-EG');
    for (const loc of LOCS) {
      await tid(page, 'promo-code-input').fill('SAVE20');
      await tid(page, 'promo-code-apply').click();
      await expect(tid(page, 'checkout-applied-promo')).toBeVisible();
      await checkA11y(page, loc, `r2-coupon-${loc}`);
      await tid(page, 'promo-code-clear').click();
    }
  });

  test('buyer return & vendor approval (US-ORD-05)', async ({ page }) => {
    await openR2(page, SF, '/returns', 'BUYER', 'ar-EG');
    await tid(page, 'return-order-card').first().click();
    await tid(page, 'photo-url-input').fill('https://cdn.orbit.test/p.jpg');
    await tid(page, 'add-photo-btn').click();
    await tid(page, 'submit-return-btn').click();
    await expect(tid(page, 'return-submitted')).toBeVisible();
    await checkA11y(page, 'ar-EG', 'r2-return-ar');
    await openR2(page, VP, '/returns', 'VENDOR', 'en');
    await page.locator('#vr-store-id').fill(id(1));
    await page.locator('button[type="submit"]').click();
    await tid(page, `approve-return-${id(5)}`).click();
    await checkA11y(page, 'en', 'r2-vreturn-en');
  });

  test('verified review & admin moderation', async ({ page }) => {
    await openR2(page, SF, `/reviews/products/${id(2)}`, 'BUYER', 'ar-EG');
    await page.locator('#rev-order-line').fill(id(4));
    await page.locator('#rev-title').fill('جودة ممتازة');
    await page.locator('#rev-body').fill('المنتج مطابق للوصف');
    await page.locator('button[type="submit"]').click();
    await expect(page.locator('[role="status"]').first()).toBeVisible();
    await checkA11y(page, 'ar-EG', 'r2-review-ar');
    await openR2(page, AP, '/moderation/reviews', 'ADMIN', 'en');
    await page.locator('button').first().click();
    await checkA11y(page, 'en', 'r2-revmod-en');
  });

  test('vendor ads & sponsored clicks (US-ADS-02)', async ({ page }) => {
    await openR2(page, VP, '/ads', 'VENDOR', 'ar-EG');
    await tid(page, 'store-id-input').fill(id(1));
    await page.locator('button[type="submit"]').click();
    await expect(tid(page, 'tab-wallet')).toBeVisible();
    await tid(page, 'tab-campaigns').click();
    await checkA11y(page, 'ar-EG', 'r2-vads-ar');
    const s = await openR2(page, SF, '/', 'BUYER', 'en');
    await expect(tid(page, 'ad-banner-slot')).toBeVisible();
    await expect(tid(page, 'sponsored-badge').first()).toBeVisible();
    await tid(page, `listing-link-${id(2)}`).click();
    if (!s.live) await expect.poll(() => s.adClicks.length).toBe(1);
    await checkA11y(page, 'en', 'r2-sads-en');
  });

  test('four-eyes payout & dispatch (US-PAY-04)', async ({ page }) => {
    const s = await openR2(page, AP, '/finance/payouts', 'ADMIN', 'en');
    await tid(page, 'batch-id-input').fill(id(7));
    await tid(page, 'load-batch-btn').click();
    await tid(page, 'review-batch-btn').click();
    await expect(tid(page, 'four-eyes-warning')).toBeVisible();
    await expect(tid(page, 'approve-batch-btn')).toBeDisabled();
    await checkA11y(page, 'en', 'r2-payout-en');
    const app = approverCreds();
    if (s.live && !app) return;
    if (s.live && app) await initR2(page, AP, 'ADMIN', app);
    else s.officer = 'officer-2';
    await page.goto(`${AP}/finance/payouts`);
    await tid(page, 'batch-id-input').fill(id(7));
    await tid(page, 'load-batch-btn').click();
    await expect(tid(page, 'four-eyes-ready')).toBeVisible();
    await tid(page, 'approve-batch-btn').click();
    const ok = tid(page, 'dispatch-summary').or(tid(page, 'step-up-banner'));
    await expect(ok).toBeVisible();
    await checkA11y(page, 'ar-EG', 'r2-payout-ar');
  });

  test('support impersonation banner & exit', async ({ page }) => {
    await openR2(page, AP, '/support', 'ADMIN', 'ar-EG');
    await tid(page, 'target-user-id-input').fill(id(8));
    await tid(page, 'open-impersonation-dialog-btn').click();
    await tid(page, 'impersonation-reason-input').fill('Refund #42');
    await tid(page, 'impersonation-duration-input').fill('15');
    await tid(page, 'confirm-impersonation-btn').click();
    await expect(tid(page, 'impersonation-banner')).toBeVisible();
    await checkA11y(page, 'ar-EG', 'r2-imp-ar');
    await checkA11y(page, 'en', 'r2-imp-en');
    await tid(page, 'exit-impersonation-btn').click();
    await expect(tid(page, 'impersonation-banner')).toBeHidden();
  });
});
