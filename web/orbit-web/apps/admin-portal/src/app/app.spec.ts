import { DOCUMENT } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { AuthStore, provideOrbitAuth } from '@orbit-web/shared/auth';
import { provideOrbitLocale } from '@orbit-web/shared/i18n';
import { App } from './app';
import { appRoutes } from './app.routes';
import { ADMIN_NAV_TRANSLATIONS } from './app.translations';

describe('Admin Portal App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [
        provideOrbitLocale('en'),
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

  it('renders admin portal shell with localized /support nav link in en LTR and toggles cleanly to ar-EG RTL', async () => {
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    http.expectOne('/bff/user').flush({
      sub: 'admin-1',
      email: 'admin@orbit.market',
      name: 'Admin',
      isImpersonating: false,
      actorId: null,
      subjectId: null,
      impersonationId: null,
      impersonationExpiresAt: null,
    });
    await fixture.whenStable();

    const doc = TestBed.inject(DOCUMENT);
    const compiled = fixture.nativeElement as HTMLElement;

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(compiled.querySelector('h1')?.textContent).toContain('Admin Portal');

    const supportLink = compiled.querySelector<HTMLAnchorElement>(
      '[data-testid="admin-nav-support"]',
    );
    expect(supportLink).not.toBeNull();
    expect(supportLink?.getAttribute('href')).toBe('/support');
    expect(supportLink?.textContent?.trim()).toBe('Support');

    compiled
      .querySelector<HTMLButtonElement>('[data-testid="locale-toggle"]')
      ?.click();
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(compiled.querySelector('h1')?.textContent).toContain('لوحة الإدارة');
    expect(supportLink?.textContent?.trim()).toBe('دعم العملاء');
    http.verify();
  });

  it('mounts the /support lazy route and maintains 100% EN/AR nav key parity', () => {
    expect(appRoutes.some((route) => route.path === 'support')).toBe(true);
    expect(Object.keys(ADMIN_NAV_TRANSLATIONS['ar-EG']).sort()).toEqual(
      Object.keys(ADMIN_NAV_TRANSLATIONS.en).sort(),
    );
  });

  it('enforces roleGuard on /finance, /moderation, /moderation/reviews, and /support routes', async () => {
    const router = TestBed.inject(Router);
    const authStore = TestBed.inject(AuthStore);

    authStore.setUnauthenticated();
    for (const path of [
      '/finance',
      '/moderation',
      '/moderation/reviews',
      '/support',
    ]) {
      await expect(router.navigateByUrl(path)).resolves.toBe(true);
      expect(router.url).toBe(
        `/account/login?returnUrl=${encodeURIComponent(path)}`,
      );
    }

    const baseUser = {
      sub: 'user-1',
      email: 'user@orbit.eg',
      name: 'User',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-05T10:00:00Z',
    };
    authStore.setAuthenticated({ ...baseUser, roles: ['Buyer'] });
    for (const path of [
      '/finance',
      '/moderation',
      '/moderation/reviews',
      '/support',
      '/unknown-admin-path',
    ]) {
      await router.navigateByUrl(path);
      expect(router.url).toBe('/account');
    }

    authStore.setAuthenticated({ ...baseUser, roles: ['Moderator'] });
    await expect(router.navigateByUrl('/moderation')).resolves.toBe(true);
    expect(router.url).toBe('/moderation');
    await expect(router.navigateByUrl('/moderation/reviews')).resolves.toBe(
      true,
    );
    expect(router.url).toBe('/moderation/reviews');
    await expect(router.navigateByUrl('/support')).resolves.toBe(true);
    expect(router.url).toBe('/account');

    authStore.setAuthenticated({ ...baseUser, roles: ['SupportAgent'] });
    await expect(router.navigateByUrl('/support')).resolves.toBe(true);
    expect(router.url).toBe('/support');
    await expect(router.navigateByUrl('/moderation')).resolves.toBe(true);
    expect(router.url).toBe('/account');
  });
});
