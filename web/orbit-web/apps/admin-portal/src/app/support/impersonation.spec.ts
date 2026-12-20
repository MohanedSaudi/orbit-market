import {
  HttpHeaders,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import { LocaleService, provideOrbitLocale } from '@orbit-web/shared/i18n';
import { ImpersonationBannerComponent } from './impersonation-banner.component';
import { ImpersonationLauncherComponent } from './impersonation-launcher.component';
import { ImpersonationStore } from './impersonation.store';
import { DOCUMENT } from '@angular/core';

const BUYER_ID = '0195f1a2-0000-7000-8000-0000000000b1';
const IMP_ID = '0195f1a2-0000-7000-8000-0000000000c9';

const START_RESPONSE = {
  impersonationId: IMP_ID,
  actorId: 'support-agent-1',
  subjectUserId: BUYER_ID,
  subjectId: 'kc-buyer-1',
  subjectEmail: 'buyer@orbit.market',
  subjectDisplayName: 'Nadia Hassan',
  startedAt: '2026-12-20T10:00:00Z',
  expiresAt: '2026-12-20T10:15:00Z',
};

describe('Support Impersonation (ORB-107)', () => {
  let http: HttpTestingController;
  let locale: LocaleService;
  let store: ImpersonationStore;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ImpersonationLauncherComponent, ImpersonationBannerComponent],
      providers: [
        provideOrbitLocale('en'),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
      ],
    }).compileComponents();

    http = TestBed.inject(HttpTestingController);
    locale = TestBed.inject(LocaleService);
    store = TestBed.inject(ImpersonationStore);
  });

  afterEach(() => {
    http.verify();
  });

  it('validates target UUID and reason locally before calling BFF', async () => {
    const fixture = TestBed.createComponent(ImpersonationLauncherComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;

    const idInput = el.querySelector<HTMLInputElement>(
      '[data-testid="target-user-id-input"]',
    )!;
    idInput.value = 'not-a-uuid';
    idInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="open-impersonation-dialog-btn"]',
    )!.click();
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('UUID');
    expect(el.querySelector('[role="dialog"]')).toBeNull();

    idInput.value = BUYER_ID;
    idInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="open-impersonation-dialog-btn"]',
    )!.click();
    await fixture.whenStable();

    expect(el.querySelector('[role="dialog"]')).not.toBeNull();
    const reasonInput = el.querySelector<HTMLTextAreaElement>(
      '[data-testid="impersonation-reason-input"]',
    )!;
    reasonInput.value = '   ';
    reasonInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="confirm-impersonation-btn"]',
    )!.click();
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain('reason');
    http.expectNone('/bff/impersonation/start');
  });

  it('starts impersonation with trimmed reason and shows persistent banner with Exit button', async () => {
    const bannerFixture = TestBed.createComponent(ImpersonationBannerComponent);
    const launcherFixture = TestBed.createComponent(
      ImpersonationLauncherComponent,
    );
    bannerFixture.detectChanges();
    http.expectOne('/bff/user').flush({
      sub: 'support-agent-1',
      isImpersonating: false,
      actorId: null,
      subjectId: null,
      name: 'Agent',
      email: 'agent@orbit.market',
      impersonationId: null,
      impersonationExpiresAt: null,
    });
    await bannerFixture.whenStable();
    await launcherFixture.whenStable();

    const bannerEl = bannerFixture.nativeElement as HTMLElement;
    const launcherEl = launcherFixture.nativeElement as HTMLElement;
    expect(
      bannerEl.querySelector('[data-testid="impersonation-banner"]'),
    ).toBeNull();

    const idInput = launcherEl.querySelector<HTMLInputElement>(
      '[data-testid="target-user-id-input"]',
    )!;
    idInput.value = BUYER_ID;
    idInput.dispatchEvent(new Event('input'));
    launcherEl
      .querySelector<HTMLButtonElement>(
        '[data-testid="open-impersonation-dialog-btn"]',
      )!
      .click();
    await launcherFixture.whenStable();

    const reasonInput = launcherEl.querySelector<HTMLTextAreaElement>(
      '[data-testid="impersonation-reason-input"]',
    )!;
    reasonInput.value = '  Investigating order #421  ';
    reasonInput.dispatchEvent(new Event('input'));
    launcherEl
      .querySelector<HTMLButtonElement>(
        '[data-testid="confirm-impersonation-btn"]',
      )!
      .click();

    const startReq = http.expectOne('/bff/impersonation/start');
    expect(startReq.request.method).toBe('POST');
    expect(startReq.request.body).toEqual({
      targetUserId: BUYER_ID,
      reason: 'Investigating order #421',
      durationMinutes: 15,
    });
    startReq.flush(START_RESPONSE);

    await launcherFixture.whenStable();
    await bannerFixture.whenStable();

    expect(launcherEl.querySelector('[role="dialog"]')).toBeNull();
    const banner = bannerEl.querySelector(
      '[data-testid="impersonation-banner"]',
    );
    expect(banner).not.toBeNull();
    expect(banner?.textContent).toContain('Nadia Hassan');
    expect(banner?.textContent).toContain('support-agent-1');

    bannerEl
      .querySelector<HTMLButtonElement>(
        '[data-testid="exit-impersonation-btn"]',
      )!
      .click();
    const stopReq = http.expectOne('/bff/impersonation/stop');
    expect(stopReq.request.method).toBe('POST');
    stopReq.flush(null, { status: 204, statusText: 'No Content' });
    await bannerFixture.whenStable();

    expect(
      bannerEl.querySelector('[data-testid="impersonation-banner"]'),
    ).toBeNull();
    expect(store.isActive()).toBe(false);
  });

  it('hydrates active impersonation on reload', async () => {
    const bannerFixture = TestBed.createComponent(ImpersonationBannerComponent);
    bannerFixture.detectChanges();
    http.expectOne('/bff/user').flush({
      sub: 'kc-buyer-1',
      isImpersonating: true,
      actorId: 'support-agent-2',
      subjectId: 'kc-buyer-1',
      name: 'Omar Ali',
      email: 'omar@orbit.market',
      impersonationId: IMP_ID,
      impersonationExpiresAt: '2026-12-20T10:30:00Z',
    });
    await bannerFixture.whenStable();

    const banner = (bannerFixture.nativeElement as HTMLElement).querySelector(
      '[data-testid="impersonation-banner"]',
    );
    expect(banner?.textContent).toContain('Omar Ali');
    expect(banner?.textContent).toContain('support-agent-2');
  });

  it('ignores 401 silently during initial banner hydration', async () => {
    const bannerFixture = TestBed.createComponent(ImpersonationBannerComponent);
    bannerFixture.detectChanges();
    http
      .expectOne('/bff/user')
      .flush({}, { status: 401, statusText: 'Unauthorized' });
    await bannerFixture.whenStable();
    expect(store.error()).toBeNull();
    expect(store.isActive()).toBe(false);
  });

  it('surfaces RFC 9457 ProblemDetails detail on 403/409/422 errors', async () => {
    const fixture = TestBed.createComponent(ImpersonationLauncherComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;

    const idInput = el.querySelector<HTMLInputElement>(
      '[data-testid="target-user-id-input"]',
    )!;
    idInput.value = BUYER_ID;
    idInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="open-impersonation-dialog-btn"]',
    )!.click();
    await fixture.whenStable();

    const reasonInput = el.querySelector<HTMLTextAreaElement>(
      '[data-testid="impersonation-reason-input"]',
    )!;
    reasonInput.value = 'Ticket #99';
    reasonInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="confirm-impersonation-btn"]',
    )!.click();

    http.expectOne('/bff/impersonation/start').flush(
      {
        detail: 'Only authorized support agents may start buyer impersonation.',
      },
      {
        status: 403,
        statusText: 'Forbidden',
        headers: new HttpHeaders({
          'content-type': 'application/problem+json',
        }),
      },
    );
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(
      'Only authorized support agents',
    );
  });

  it('toggles launcher, dialog, and banner seamlessly between en LTR and ar-EG RTL', async () => {
    const bannerFixture = TestBed.createComponent(ImpersonationBannerComponent);
    const launcherFixture = TestBed.createComponent(
      ImpersonationLauncherComponent,
    );
    bannerFixture.detectChanges();
    http.expectOne('/bff/user').flush({
      sub: 'kc-buyer-1',
      isImpersonating: true,
      actorId: 'support-agent-1',
      subjectId: 'kc-buyer-1',
      name: 'Nadia Hassan',
      email: 'nadia@orbit.market',
      impersonationId: IMP_ID,
      impersonationExpiresAt: '2026-12-20T10:15:00Z',
    });
    await bannerFixture.whenStable();
    await launcherFixture.whenStable();

    const doc = TestBed.inject(DOCUMENT);
    locale.setLocale('ar-EG');
    await bannerFixture.whenStable();
    await launcherFixture.whenStable();

    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(
      (launcherFixture.nativeElement as HTMLElement).textContent,
    ).toContain('انتحال صفة المشتري');
    expect(
      (bannerFixture.nativeElement as HTMLElement).querySelector(
        '[data-testid="exit-impersonation-btn"]',
      )?.textContent,
    ).toContain('إنهاء');
  });
});
