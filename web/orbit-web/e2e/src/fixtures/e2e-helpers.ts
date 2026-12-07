import AxeBuilder from '@axe-core/playwright';
import { expect, Page } from '@playwright/test';

declare const process: {
  readonly env: Record<string, string | undefined>;
};

export type LocaleCode = 'ar-EG' | 'en';
export type UserRoleKey = 'BUYER' | 'VENDOR' | 'ADMIN';

export interface Credentials {
  readonly email: string;
  readonly password: string;
}

export const E2E_URLS = {
  storefront: process.env['E2E_STOREFRONT_URL'] ?? 'http://127.0.0.1:4200',
  vendorPortal: process.env['E2E_VENDOR_URL'] ?? 'http://127.0.0.1:4201',
  adminPortal: process.env['E2E_ADMIN_URL'] ?? 'http://127.0.0.1:4202',
} as const;

const WCAG_TAGS = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

/** Reads seeded test credentials from environment variables; returns null when unset. */
export function getCredentials(role: UserRoleKey): Credentials | null {
  const email = process.env[`E2E_${role}_EMAIL`];
  const password = process.env[`E2E_${role}_PASSWORD`];
  if (!email || !password) {
    return null;
  }
  return { email, password };
}

/** Switches the portal locale via the shell toggle if needed and asserts html lang and dir. */
export async function setLocaleAndAssertDirection(
  page: Page,
  targetLocale: LocaleCode,
): Promise<void> {
  const html = page.locator('html');
  const currentLang = await html.getAttribute('lang');
  if (currentLang !== targetLocale) {
    await page.getByTestId('locale-toggle').click();
  }
  const expectedDir = targetLocale === 'ar-EG' ? 'rtl' : 'ltr';
  await expect(html).toHaveAttribute('lang', targetLocale);
  await expect(html).toHaveAttribute('dir', expectedDir);
}

/** Scans the active page with axe-core WCAG 2.2 AA rules and fails on critical/serious issues. */
export async function assertNoCriticalOrSeriousA11yViolations(
  page: Page,
  contextLabel: string,
): Promise<void> {
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  const blocking = results.violations.filter(
    (v) => v.impact === 'critical' || v.impact === 'serious',
  );
  const summary = blocking
    .map(
      (v) =>
        `[${v.impact}] ${v.id}: ${v.help} (${v.nodes.length} nodes) -> ${v.helpUrl}`,
    )
    .join('\n');
  expect(
    blocking,
    `WCAG 2.2 AA violations on ${contextLabel}:\n${summary}`,
  ).toEqual([]);
}

/** Signs in through the BFF/Keycloak OIDC redirect when live stack credentials are present. */
export async function signInViaKeycloakIfConfigured(
  page: Page,
  portalBaseUrl: string,
  creds: Credentials,
): Promise<void> {
  await page.goto(`${portalBaseUrl}/bff/login`);
  await page.locator('#username').fill(creds.email);
  await page.locator('#password').fill(creds.password);
  await page.locator('#kc-login').click();
  await page.waitForURL((url) => url.origin === new URL(portalBaseUrl).origin);
}
