import { expect, test } from '@playwright/test';
import {
  assertNoCriticalOrSeriousA11yViolations,
  E2E_URLS,
  LocaleCode,
  setLocaleAndAssertDirection,
} from './fixtures/e2e-helpers';

interface RouteAuditTarget {
  readonly portal: string;
  readonly baseUrl: string;
  readonly path: string;
  readonly locales: readonly LocaleCode[];
}

const AUDIT_TARGETS: readonly RouteAuditTarget[] = [
  {
    portal: 'storefront',
    baseUrl: E2E_URLS.storefront,
    path: '/',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'storefront',
    baseUrl: E2E_URLS.storefront,
    path: '/cart',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'storefront',
    baseUrl: E2E_URLS.storefront,
    path: '/checkout',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'storefront',
    baseUrl: E2E_URLS.storefront,
    path: '/orders',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'storefront',
    baseUrl: E2E_URLS.storefront,
    path: '/account/login',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'vendor',
    baseUrl: E2E_URLS.vendorPortal,
    path: '/onboarding',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'vendor',
    baseUrl: E2E_URLS.vendorPortal,
    path: '/catalog',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'vendor',
    baseUrl: E2E_URLS.vendorPortal,
    path: '/inventory-pricing',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'vendor',
    baseUrl: E2E_URLS.vendorPortal,
    path: '/orders',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'vendor',
    baseUrl: E2E_URLS.vendorPortal,
    path: '/dashboard',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'vendor',
    baseUrl: E2E_URLS.vendorPortal,
    path: '/payouts',
    locales: ['ar-EG', 'en'],
  },
  {
    portal: 'admin',
    baseUrl: E2E_URLS.adminPortal,
    path: '/moderation',
    locales: ['en', 'ar-EG'],
  },
  {
    portal: 'admin',
    baseUrl: E2E_URLS.adminPortal,
    path: '/finance',
    locales: ['en', 'ar-EG'],
  },
];

test.describe('WCAG 2.2 AA & RTL/LTR Accessibility Matrix', () => {
  for (const target of AUDIT_TARGETS) {
    for (const locale of target.locales) {
      test(`${target.portal} ${target.path} [${locale}] passes WCAG 2.2 AA`, async ({
        page,
      }) => {
        await page.goto(`${target.baseUrl}${target.path}`);
        await page.keyboard.press('Tab');
        await expect(page.locator(':focus')).toBeVisible();

        await setLocaleAndAssertDirection(page, locale);
        await expect(page.locator('h1')).toHaveCount(1);
        await expect(page.locator('main')).toHaveCount(1);

        await assertNoCriticalOrSeriousA11yViolations(
          page,
          `${target.portal}:${target.path}:${locale}`,
        );
      });
    }
  }
});
