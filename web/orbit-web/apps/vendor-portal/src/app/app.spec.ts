import { DOCUMENT } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthStore, provideOrbitAuth } from '@orbit-web/shared/auth';
import { App } from './app';
import { appRoutes } from './app.routes';
import { VENDOR_NAV_TRANSLATIONS } from './app.translations';

describe('Vendor Portal App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideRouter(appRoutes),
        provideOrbitAuth({
          loginRoute: '/account/login',
          unauthorizedRedirectRoute: '/account',
        }),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    }).compileComponents();
  });

  it('renders vendor portal shell with localized /ads nav link in ar-EG RTL and toggles cleanly to en LTR', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const doc = TestBed.inject(DOCUMENT);
    const compiled = fixture.nativeElement as HTMLElement;

    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(compiled.querySelector('h1')?.textContent).toContain(
      'بوابة البائعين',
    );

    const adsLink = compiled.querySelector<HTMLAnchorElement>(
      '[data-testid="vendor-nav-ads"]',
    );
    expect(adsLink).not.toBeNull();
    expect(adsLink?.getAttribute('href')).toBe('/ads');
    expect(adsLink?.textContent?.trim()).toBe('الإعلانات');

    compiled
      .querySelector<HTMLButtonElement>('[data-testid="locale-toggle"]')
      ?.click();
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(compiled.querySelector('h1')?.textContent).toContain(
      'Vendor Portal',
    );
    expect(adsLink?.textContent?.trim()).toBe('Ads');
  });

  it('mounts the /ads lazy route and maintains 100% EN/AR nav key parity', () => {
    expect(appRoutes.some((route) => route.path === 'ads')).toBe(true);
    expect(Object.keys(VENDOR_NAV_TRANSLATIONS['ar-EG']).sort()).toEqual(
      Object.keys(VENDOR_NAV_TRANSLATIONS.en).sort(),
    );
  });

  it('enforces authGuard on /onboarding and storeScopedVendorGuard on /catalog, /promotions, /tier-plan, and /ads', async () => {
    const router = TestBed.inject(Router);
    const authStore = TestBed.inject(AuthStore);

    authStore.setUnauthenticated();
    for (const path of [
      '/onboarding',
      '/catalog',
      '/promotions',
      '/tier-plan',
      '/ads',
    ]) {
      await expect(router.navigateByUrl(path)).resolves.toBe(true);
      expect(router.url).toBe(
        `/account/login?returnUrl=${encodeURIComponent(path)}`,
      );
    }

    const baseUser = {
      sub: 'u-1',
      email: 'u@orbit.eg',
      name: 'User',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-05T10:00:00Z',
    };
    authStore.setAuthenticated({ ...baseUser, roles: ['Buyer'] });
    await expect(router.navigateByUrl('/onboarding')).resolves.toBe(true);
    expect(router.url).toBe('/onboarding');
    for (const path of ['/catalog', '/promotions', '/tier-plan', '/ads']) {
      await router.navigateByUrl(path);
      expect(router.url).toBe('/account');
    }

    authStore.setAuthenticated({ ...baseUser, roles: ['VendorOwner'] });
    for (const path of ['/catalog', '/promotions', '/tier-plan', '/ads']) {
      await expect(router.navigateByUrl(path)).resolves.toBe(true);
      expect(router.url).toBe(path);
    }
    await expect(router.navigateByUrl('/ads/not-a-uuid')).resolves.toBe(true);
    expect(router.url).toBe('/account');
  });
});
