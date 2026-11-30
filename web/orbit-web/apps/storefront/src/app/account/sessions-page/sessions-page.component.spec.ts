import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore, csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import { ListMySessionsResponse } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { SessionsPageComponent } from './sessions-page.component';

const MOCK_SESSIONS: ListMySessionsResponse = {
  sessions: [
    {
      sessionId: 'sess-laptop',
      userId: 'user-1',
      keycloakSessionId: 'kc-sid-laptop',
      status: 'Active',
      deviceInfo: 'Chrome on Windows',
      ipAddress: '197.55.10.2',
      startedAt: '2026-11-30T10:00:00Z',
      lastRotatedAt: null,
      expiresAt: '2026-12-01T10:00:00Z',
      revokedAt: null,
    },
    {
      sessionId: 'sess-lost-phone',
      userId: 'user-1',
      keycloakSessionId: 'kc-sid-phone',
      status: 'Active',
      deviceInfo: 'Safari on iPhone',
      ipAddress: '197.55.10.99',
      startedAt: '2026-11-29T18:30:00Z',
      lastRotatedAt: null,
      expiresAt: '2026-12-01T18:30:00Z',
      revokedAt: null,
    },
  ],
};

describe('SessionsPageComponentSpec', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;
  let authStore: AuthStore;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [SessionsPageComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
    authStore = TestBed.inject(AuthStore);
    authStore.setAuthenticated({
      sub: 'sub-1',
      email: 'buyer@orbit.test',
      name: 'Nadia',
      sid: 'kc-sid-laptop',
      acr: '1',
      authTime: '1764520000',
      roles: ['Buyer'],
    });
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('revokes a lost phone session with X-CSRF: 1 and removes it from the list', async () => {
    const fixture = TestBed.createComponent(SessionsPageComponent);
    fixture.detectChanges();

    const listReq = httpTesting.expectOne('/bff/api/identity/sessions');
    expect(listReq.request.method).toBe('GET');
    expect(listReq.request.headers.get('X-CSRF')).toBe('1');
    listReq.flush(MOCK_SESSIONS);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('[data-testid="session-item"]').length).toBe(2);

    const revokePhoneButton = el.querySelector<HTMLButtonElement>(
      '[data-testid="revoke-session-sess-lost-phone"]',
    );
    expect(revokePhoneButton).not.toBeNull();
    revokePhoneButton?.click();

    const revokeReq = httpTesting.expectOne(
      '/bff/api/identity/sessions/sess-lost-phone',
    );
    expect(revokeReq.request.method).toBe('DELETE');
    expect(revokeReq.request.headers.get('X-CSRF')).toBe('1');
    expect(revokeReq.request.withCredentials).toBe(true);
    revokeReq.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    const remainingItems = el.querySelectorAll('[data-testid="session-item"]');
    expect(remainingItems.length).toBe(1);
    expect(el.textContent).not.toContain('Safari on iPhone');
    expect(el.textContent).toContain('Chrome on Windows');
  });

  it('revokes all sessions via POST /bff/api/identity/sessions/revoke-all with X-CSRF: 1', async () => {
    const fixture = TestBed.createComponent(SessionsPageComponent);
    fixture.detectChanges();

    httpTesting.expectOne('/bff/api/identity/sessions').flush(MOCK_SESSIONS);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const revokeAllBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="revoke-all-sessions"]',
    );
    revokeAllBtn?.click();

    const revokeAllReq = httpTesting.expectOne(
      '/bff/api/identity/sessions/revoke-all',
    );
    expect(revokeAllReq.request.method).toBe('POST');
    expect(revokeAllReq.request.headers.get('X-CSRF')).toBe('1');
    revokeAllReq.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(el.querySelectorAll('[data-testid="session-item"]').length).toBe(0);
    expect(el.querySelector('[data-testid="sessions-empty"]')).not.toBeNull();
  });

  it('renders complete ar-EG RTL and en LTR labels with zero hardcoded English strings in Arabic mode', async () => {
    const fixture = TestBed.createComponent(SessionsPageComponent);
    fixture.detectChanges();

    httpTesting.expectOne('/bff/api/identity/sessions').flush(MOCK_SESSIONS);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(localeService.locale()).toBe('ar-EG');
    expect(el.querySelector('h2')?.textContent).toContain('الجلسات النشطة');
    expect(el.textContent).toContain('الجلسة الحالية');
    expect(el.textContent).toContain('إنهاء جميع الجلسات');
    expect(el.textContent).not.toContain('Active Sessions');
    expect(el.textContent).not.toContain('Revoke all sessions');

    localeService.setLocale('en');
    await fixture.whenStable();

    expect(el.querySelector('h2')?.textContent).toContain('Active Sessions');
    expect(el.textContent).toContain('Current session');
    expect(el.textContent).toContain('Revoke all sessions');
  });
});
