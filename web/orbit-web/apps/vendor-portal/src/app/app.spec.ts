import { DOCUMENT } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { provideOrbitAuth } from '@orbit-web/shared/auth';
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

  it('mounts /account/login, /account, and ** wildcard routes without NG04002', async () => {
    const router = TestBed.inject(Router);
    await expect(
      router.navigateByUrl('/account/login?returnUrl=%2Fads'),
    ).resolves.toBe(true);
    expect(router.url).toBe('/account/login?returnUrl=%2Fads');

    await expect(router.navigateByUrl('/account')).resolves.toBe(true);
    expect(router.url).toBe('/account');

    await expect(router.navigateByUrl('/non-existent-route')).resolves.toBe(
      true,
    );
    expect(router.url).toBe('/onboarding');
  });
});
