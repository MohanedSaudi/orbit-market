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
import { provideRouter } from '@angular/router';
import {
  AuthStore,
  BrowserNavigationService,
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService, provideOrbitLocale } from '@orbit-web/shared/i18n';
import { PayoutBatchesComponent } from './payout-batches.component';
import { PayoutBatchDto, SendPayoutsResponse } from './payout-batches.models';
import { PAYOUT_BATCHES_ROUTES } from './payout-batches.routes';

const BATCH_ID = '0195f1a2-0000-7000-8000-000000000101';
const OFFICER_A_ID = '0195f1a2-0000-7000-8000-00000000000a';
const OFFICER_B_ID = '0195f1a2-0000-7000-8000-00000000000b';

const BUILT_BATCH: PayoutBatchDto = {
  id: BATCH_ID,
  idempotencyKey: 'payout-2026-12-15-egp',
  currencyCode: 'EGP',
  totalAmountMinorUnits: 250000,
  status: 'Built',
  builtBy: null,
  builtAt: '2026-12-15T06:00:00Z',
  reviewedBy: null,
  reviewedAt: null,
  approvedBy: null,
  approvedAt: null,
  sendingStartedAt: null,
  completedAt: null,
  lines: [
    {
      id: '0195f1a2-0000-7000-8000-000000000201',
      vendorId: '0195f1a2-0000-7000-8000-000000000301',
      bankAccountId: '0195f1a2-0000-7000-8000-000000000401',
      maskedIban: 'EG38****0002',
      amountMinorUnits: 250000,
      currencyCode: 'EGP',
      lineIdempotencyKey: 'payout-2026-12-15-egp:v1',
      status: 'Pending',
      bankTransferReference: null,
      ledgerJournalEntryId: null,
      failureReason: null,
      processedAt: null,
    },
  ],
};

const REVIEWED_BATCH: PayoutBatchDto = {
  ...BUILT_BATCH,
  status: 'Reviewed',
  reviewedBy: OFFICER_A_ID,
  reviewedAt: '2026-12-15T08:00:00Z',
};

const DISPATCHED_RESPONSE: SendPayoutsResponse = {
  batch: {
    ...REVIEWED_BATCH,
    status: 'Completed',
    approvedBy: OFFICER_B_ID,
    approvedAt: '2026-12-15T09:00:00Z',
    sendingStartedAt: '2026-12-15T09:00:01Z',
    completedAt: '2026-12-15T09:00:03Z',
    lines: [
      {
        ...BUILT_BATCH.lines[0],
        status: 'Sent',
        bankTransferReference: 'BANK-REF-8812',
        ledgerJournalEntryId: '0195f1a2-0000-7000-8000-000000000501',
        processedAt: '2026-12-15T09:00:03Z',
      },
    ],
  },
  sentCount: 1,
  failedCount: 0,
  alreadyProcessed: false,
};

function setSignedInOfficer(
  authStore: AuthStore,
  sub: string,
  name: string,
  acr = '1',
): void {
  authStore.setAuthenticated({
    sub,
    email: `${name.toLowerCase().replace(/\s+/g, '.')}@orbit.market`,
    name,
    sid: `sid-${sub}`,
    acr,
    authTime: '2026-12-15T07:50:00Z',
    roles: ['Finance'],
  });
}

describe('PayoutBatchesComponent', () => {
  let httpTesting: HttpTestingController;
  let authStore: AuthStore;
  let localeService: LocaleService;
  let navigatedUrls: string[];

  beforeEach(async () => {
    navigatedUrls = [];
    const mockNavigation: Pick<
      BrowserNavigationService,
      'navigateExternal' | 'getCurrentRelativeUrl'
    > = {
      navigateExternal: (url: string) => {
        navigatedUrls.push(url);
      },
      getCurrentRelativeUrl: () => '/finance/payouts',
    };

    await TestBed.configureTestingModule({
      imports: [PayoutBatchesComponent],
      providers: [
        provideRouter([]),
        provideOrbitLocale('en'),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
        { provide: BrowserNavigationService, useValue: mockNavigation },
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    authStore = TestBed.inject(AuthStore);
    localeService = TestBed.inject(LocaleService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('disables Approve button for Officer A after Officer A reviews a batch', () => {
    setSignedInOfficer(authStore, OFFICER_A_ID, 'Officer A');
    const fixture = TestBed.createComponent(PayoutBatchesComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/payments/payout-batches')
      .flush([BUILT_BATCH]);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const reviewBtn = el.querySelector(
      '[data-testid="review-batch-btn"]',
    ) as HTMLButtonElement;
    const approveBtn = el.querySelector(
      '[data-testid="approve-batch-btn"]',
    ) as HTMLButtonElement;

    expect(reviewBtn.disabled).toBe(false);
    expect(approveBtn.disabled).toBe(true);

    reviewBtn.click();

    const reviewReq = httpTesting.expectOne(
      `/bff/api/v1/payments/payout-batches/${BATCH_ID}/review`,
    );
    expect(reviewReq.request.method).toBe('POST');
    expect(reviewReq.request.headers.get('X-CSRF')).toBe('1');
    expect(reviewReq.request.withCredentials).toBe(true);
    reviewReq.flush(REVIEWED_BATCH);
    fixture.detectChanges();

    expect(approveBtn.disabled).toBe(true);
    expect(
      el.querySelector('[data-testid="four-eyes-warning"]')?.textContent,
    ).toContain('another Finance officer must approve');
    expect(
      el.querySelector('[data-testid="reviewer-identity"]')?.textContent,
    ).toContain(OFFICER_A_ID);
  });

  it('triggers BFF step-up MFA on 401 for Officer B and dispatches batch after retry', () => {
    setSignedInOfficer(authStore, OFFICER_B_ID, 'Officer B', '1');
    const fixture = TestBed.createComponent(PayoutBatchesComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/payments/payout-batches')
      .flush([REVIEWED_BATCH]);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const approveBtn = el.querySelector(
      '[data-testid="approve-batch-btn"]',
    ) as HTMLButtonElement;

    expect(approveBtn.disabled).toBe(false);
    expect(
      el.querySelector('[data-testid="current-officer-identity"]')?.textContent,
    ).toContain(OFFICER_B_ID);
    expect(
      el.querySelector('[data-testid="reviewer-identity"]')?.textContent,
    ).toContain(OFFICER_A_ID);

    approveBtn.click();

    const firstApproveReq = httpTesting.expectOne(
      `/bff/api/v1/payments/payout-batches/${BATCH_ID}/approve`,
    );
    expect(firstApproveReq.request.method).toBe('POST');
    expect(firstApproveReq.request.headers.get('X-CSRF')).toBe('1');
    firstApproveReq.flush(
      {
        type: 'https://orbit.market/problems/insufficient-user-authentication',
        title: 'Step-up authentication required',
        status: 401,
        error: 'insufficient_user_authentication',
      },
      {
        status: 401,
        statusText: 'Unauthorized',
        headers: new HttpHeaders({
          'WWW-Authenticate':
            'Bearer error="insufficient_user_authentication", acr_values="2", max_age="300"',
        }),
      },
    );
    fixture.detectChanges();

    expect(navigatedUrls).toEqual([
      '/bff/login?acr_values=2&max_age=300&returnUrl=%2Ffinance%2Fpayouts',
    ]);
    expect(
      el.querySelector('[data-testid="step-up-banner"]')?.textContent,
    ).toContain('Step-up MFA');

    // Retry after Officer B completes step-up MFA
    setSignedInOfficer(authStore, OFFICER_B_ID, 'Officer B', '2');
    approveBtn.click();

    httpTesting
      .expectOne(`/bff/api/v1/payments/payout-batches/${BATCH_ID}/approve`)
      .flush(DISPATCHED_RESPONSE);
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="step-up-banner"]')).toBeNull();
    expect(
      el.querySelector('[data-testid="approver-identity"]')?.textContent,
    ).toContain(OFFICER_B_ID);
    expect(
      el.querySelector('[data-testid="dispatch-summary"]')?.textContent,
    ).toContain('Sent lines1');
    expect(el.textContent).toContain('BANK-REF-8812');
    expect(el.textContent).toContain('Completed');
  });

  it('supports direct Batch ID review fallback when list endpoint returns 404 and renders Arabic RTL', () => {
    setSignedInOfficer(authStore, OFFICER_A_ID, 'Officer A');
    localeService.setLocale('ar-EG');
    const fixture = TestBed.createComponent(PayoutBatchesComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/payments/payout-batches')
      .flush({ detail: 'Not found' }, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const section = el.querySelector('section.payouts-page') as HTMLElement;
    expect(section.getAttribute('dir')).toBe('rtl');
    expect(section.textContent).toContain('مراجعة واعتماد دفعات التحويل');

    const input = el.querySelector(
      '[data-testid="batch-id-input"]',
    ) as HTMLInputElement;
    input.value = BATCH_ID;
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const reviewBtn = el.querySelector(
      '[data-testid="review-batch-btn"]',
    ) as HTMLButtonElement;
    expect(reviewBtn.disabled).toBe(false);
    reviewBtn.click();

    httpTesting
      .expectOne(`/bff/api/v1/payments/payout-batches/${BATCH_ID}/review`)
      .flush(REVIEWED_BATCH);
    fixture.detectChanges();

    expect(
      (
        el.querySelector(
          '[data-testid="approve-batch-btn"]',
        ) as HTMLButtonElement
      ).disabled,
    ).toBe(true);
    expect(PAYOUT_BATCHES_ROUTES[0].canActivate?.length).toBe(1);
  });

  it('displays ProblemDetails error without MFA redirect on 403 four-eyes rejection', () => {
    setSignedInOfficer(authStore, OFFICER_B_ID, 'Officer B', '2');
    const fixture = TestBed.createComponent(PayoutBatchesComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/payments/payout-batches')
      .flush([REVIEWED_BATCH]);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    (
      el.querySelector('[data-testid="approve-batch-btn"]') as HTMLButtonElement
    ).click();

    httpTesting
      .expectOne(`/bff/api/v1/payments/payout-batches/${BATCH_ID}/approve`)
      .flush(
        {
          title: 'Forbidden',
          status: 403,
          detail:
            'Approver must be different from the batch reviewer and builder.',
        },
        { status: 403, statusText: 'Forbidden' },
      );
    fixture.detectChanges();

    expect(navigatedUrls).toEqual([]);
    expect(
      el.querySelector('[data-testid="payouts-error"]')?.textContent,
    ).toContain('Approver must be different');
  });
});
