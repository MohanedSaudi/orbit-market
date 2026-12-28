import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRoute,
  convertToParamMap,
  provideRouter,
} from '@angular/router';
import { csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  AdsManagerComponent,
  ORBIT_WINDOW_NAVIGATOR,
} from './ads-manager.component';
import {
  AdWalletOverviewResponse,
  buildMonthCalendarDays,
  calculateCtr,
  calculateRoas,
  CampaignPerformanceDto,
  estimatePlacementFee,
  formatMinorUnits,
  isWalletLow,
  parseMajorToMinorUnits,
  PlacementBookingDto,
  PlacementSlotDto,
} from './ads.models';

const STORE_ID = '0195f1a2-0000-7000-8000-000000000115';
const SLOT_ID = '0195f1a2-0000-7000-8000-000000000201';
const BOOKING_ID = '0195f1a2-0000-7000-8000-000000000301';
const CAMPAIGN_ID = '0195f1a2-0000-7000-8000-000000000401';

const LOW_WALLET_RESPONSE: AdWalletOverviewResponse = {
  wallet: {
    walletId: '0195f1a2-0000-7000-8000-000000000099',
    storeId: STORE_ID,
    balanceMinorUnits: 45_000,
    lowBalanceThresholdMinorUnits: 50_000,
    currencyCode: 'EGP',
    updatedAt: '2026-12-21T10:00:00Z',
  },
  entries: [
    {
      entryId: '0195f1a2-0000-7000-8000-000000000501',
      walletId: '0195f1a2-0000-7000-8000-000000000099',
      direction: 'Credit',
      kind: 'TopUp',
      amountMinorUnits: 100_000,
      balanceAfterMinorUnits: 100_000,
      currencyCode: 'EGP',
      reference: 'TOPUP-001',
      occurredAt: '2026-12-20T08:00:00Z',
    },
  ],
};

const SLOTS: readonly PlacementSlotDto[] = [
  {
    slotId: SLOT_ID,
    code: 'HOME_HERO',
    nameEn: 'Homepage Hero Banner',
    nameAr: 'بانر الصفحة الرئيسية',
    dailyRateMinorUnits: 25_000,
    currencyCode: 'EGP',
    minDurationDays: 2,
    maxDurationDays: 7,
    isActive: true,
  },
];

const BOOKINGS: readonly PlacementBookingDto[] = [
  {
    bookingId: BOOKING_ID,
    slotId: SLOT_ID,
    storeId: STORE_ID,
    startsAt: '2026-12-25T00:00:00Z',
    endsAt: '2026-12-27T00:00:00Z',
    totalFeeMinorUnits: 50_000,
    currencyCode: 'EGP',
    creativeUrl: 'https://cdn.orbit.example/hero.png',
    status: 'Booked',
  },
];

const CAMPAIGNS: readonly CampaignPerformanceDto[] = [
  {
    campaignId: CAMPAIGN_ID,
    storeId: STORE_ID,
    name: 'Winter Electronics Push',
    status: 'BudgetExhausted',
    maxCpcMinorUnits: 150,
    dailyBudgetLimitMinorUnits: 10_000,
    dailyBudgetSpentMinorUnits: 10_000,
    currencyCode: 'EGP',
    budgetDate: '2026-12-21',
    scheduleStartsAt: null,
    scheduleEndsAt: null,
    impressions: 2_000,
    clicks: 100,
    spendMinorUnits: 10_000,
    conversions: 8,
    revenueMinorUnits: 40_000,
  },
];

describe('ads.models helpers', () => {
  it('handles ISO-4217 2- and 3-decimal currencies', () => {
    expect(parseMajorToMinorUnits('125.50', 'EGP')).toBe(12_550);
    expect(parseMajorToMinorUnits('1.255', 'KWD')).toBe(1_255);
    expect(parseMajorToMinorUnits('1.255', 'EGP')).toBeNull();
    expect(parseMajorToMinorUnits('-5', 'EGP')).toBeNull();
    expect(formatMinorUnits(1_255, 'KWD', 'en')).toContain('1.255');
  });

  it('detects low wallet, CTR, ROAS, calendar overlaps, and fee bounds', () => {
    expect(isWalletLow(LOW_WALLET_RESPONSE.wallet)).toBe(true);
    expect(
      isWalletLow({ ...LOW_WALLET_RESPONSE.wallet, balanceMinorUnits: 90_000 }),
    ).toBe(false);
    expect(calculateCtr(100, 2_000)).toBeCloseTo(0.05);
    expect(calculateCtr(1, 0)).toBeNull();
    expect(calculateRoas(40_000, 10_000)).toBeCloseTo(4);

    const days = buildMonthCalendarDays(
      2026,
      11,
      BOOKINGS,
      '2026-12-22',
      '2026-12-23',
      '2026-12-21',
    );
    expect(days.find((d) => d.isoDate === '2026-12-25')?.state).toBe('booked');
    expect(days.find((d) => d.isoDate === '2026-12-22')?.state).toBe(
      'selected',
    );

    expect(
      estimatePlacementFee(SLOTS[0], '2026-12-22', '2026-12-22', BOOKINGS),
    ).toMatchObject({ valid: false, reason: 'belowMin' });
    expect(
      estimatePlacementFee(SLOTS[0], '2026-12-24', '2026-12-26', BOOKINGS),
    ).toMatchObject({ valid: false, reason: 'overlap' });
    expect(
      estimatePlacementFee(SLOTS[0], '2026-12-22', '2026-12-24', BOOKINGS),
    ).toMatchObject({
      valid: true,
      days: 3,
      totalFeeMinorUnits: 75_000,
    });
  });
});

describe('AdsManagerComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;
  let navigatedUrls: string[];

  beforeEach(async () => {
    navigatedUrls = [];
    await TestBed.configureTestingModule({
      imports: [AdsManagerComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        {
          provide: ORBIT_WINDOW_NAVIGATOR,
          useValue: (url: string) => navigatedUrls.push(url),
        },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({ storeId: STORE_ID }),
              queryParamMap: convertToParamMap({}),
            },
          },
        },
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
    localeService.setLocale('en');
  });

  afterEach(() => {
    httpTesting.verify();
  });

  function flushInitialLoad(
    wallet: AdWalletOverviewResponse = LOW_WALLET_RESPONSE,
    campaigns: readonly CampaignPerformanceDto[] = CAMPAIGNS,
  ): void {
    httpTesting
      .expectOne(`/bff/api/v1/ads/stores/${STORE_ID}/wallet`)
      .flush(wallet);
    httpTesting.expectOne('/bff/api/v1/ads/placement-slots').flush(SLOTS);
    httpTesting
      .expectOne(`/bff/api/v1/ads/stores/${STORE_ID}/campaigns`)
      .flush(campaigns);
    httpTesting
      .expectOne((r) =>
        r.url.includes(
          `/bff/api/v1/ads/stores/${STORE_ID}/placements/calendar`,
        ),
      )
      .flush({ bookings: BOOKINGS });
  }

  it('renders wallet low and budget exhausted badges in EN (LTR) and AR (RTL)', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.getAttribute('dir')).toBe('ltr');
    expect(
      el.querySelector('[data-testid="wallet-low-badge"]')?.textContent,
    ).toContain('Wallet Low');
    expect(
      el.querySelector('[data-testid="exhausted-count"]')?.textContent,
    ).toContain('1');

    localeService.setLocale('ar-EG');
    fixture.detectChanges();
    expect(el.getAttribute('dir')).toBe('rtl');
    expect(
      el.querySelector('[data-testid="wallet-low-badge"]')?.textContent,
    ).toContain('الرصيد منخفض');

    el.querySelector<HTMLButtonElement>(
      '[data-testid="tab-campaigns"]',
    )?.click();
    fixture.detectChanges();
    expect(
      el.querySelector('[data-testid="budget-exhausted-badge"]')?.textContent,
    ).toContain('نفدت الميزانية');
  });

  it('hides wallet low badge when balance exceeds threshold', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad({
      ...LOW_WALLET_RESPONSE,
      wallet: { ...LOW_WALLET_RESPONSE.wallet, balanceMinorUnits: 120_000 },
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="wallet-low-badge"]')).toBeNull();
  });

  it('submits wallet top-up and sales transfer with Idempotency-Key and surfaces ProblemDetails errors', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const topUpInput = el.querySelector(
      '[data-testid="topup-amount-input"]',
    ) as HTMLInputElement;
    topUpInput.value = '200.00';
    topUpInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="topup-submit"]',
    )?.click();
    fixture.detectChanges();

    const topUpReq = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    expect(topUpReq.request.method).toBe('POST');
    expect(topUpReq.request.headers.get('Idempotency-Key')).toBeTruthy();
    expect(topUpReq.request.body).toEqual({
      amountMinorUnits: 20_000,
      currencyCode: 'EGP',
      paymentMethod: 'card',
    });
    topUpReq.flush({
      topUpId: 't-1',
      paymentIntentId: 'p-1',
      amountMinorUnits: 20_000,
      currencyCode: 'EGP',
      clientToken: null,
      redirectUrl: null,
    });
    fixture.detectChanges();
    expect(
      el.querySelector('[data-testid="status-banner"]')?.textContent,
    ).toContain('top-up initiated');

    const transferInput = el.querySelector(
      '[data-testid="transfer-amount-input"]',
    ) as HTMLInputElement;
    transferInput.value = '50.00';
    transferInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="transfer-submit"]',
    )?.click();
    fixture.detectChanges();

    const transferReq = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/transfers`,
    );
    expect(transferReq.request.headers.get('Idempotency-Key')).toBeTruthy();
    transferReq.flush(
      { title: 'Conflict', status: 409, detail: 'Insufficient sales balance.' },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();
    expect(
      el.querySelector('[data-testid="error-banner"]')?.textContent,
    ).toContain('Insufficient sales balance.');
  });

  it('books and cancels a fixed placement slot from the calendar tab', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    el.querySelector<HTMLButtonElement>(
      '[data-testid="tab-placements"]',
    )?.click();
    fixture.detectChanges();

    const startInput = el.querySelector(
      '[data-testid="booking-start-input"]',
    ) as HTMLInputElement;
    const endInput = el.querySelector(
      '[data-testid="booking-end-input"]',
    ) as HTMLInputElement;
    startInput.value = '2026-12-22';
    startInput.dispatchEvent(new Event('input'));
    endInput.value = '2026-12-23';
    endInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    el.querySelector<HTMLButtonElement>(
      '[data-testid="book-slot-btn"]',
    )?.click();
    fixture.detectChanges();

    const bookReq = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/placements/bookings`,
    );
    expect(bookReq.request.method).toBe('POST');
    expect(bookReq.request.headers.get('Idempotency-Key')).toBeTruthy();
    bookReq.flush({
      bookingId: '0195f1a2-0000-7000-8000-000000000399',
      slotId: SLOT_ID,
      storeId: STORE_ID,
      startsAt: '2026-12-22T00:00:00Z',
      endsAt: '2026-12-24T00:00:00Z',
      totalFeeMinorUnits: 50_000,
      currencyCode: 'EGP',
      walletBalanceAfterMinorUnits: 0,
    });
    fixture.detectChanges();

    el.querySelector<HTMLButtonElement>(
      `[data-testid="cancel-booking-${BOOKING_ID}"]`,
    )?.click();
    fixture.detectChanges();

    const cancelReq = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/placements/bookings/${BOOKING_ID}/cancel`,
    );
    expect(cancelReq.request.method).toBe('POST');
    cancelReq.flush({
      bookingId: BOOKING_ID,
      refundMinorUnits: 50_000,
      currencyCode: 'EGP',
    });
    fixture.detectChanges();
    expect(
      el.querySelector('[data-testid="status-banner"]')?.textContent,
    ).toContain('cancelled');
  });

  it('creates a PPC campaign and updates bid/budget controls', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    el.querySelector<HTMLButtonElement>(
      '[data-testid="tab-campaigns"]',
    )?.click();
    fixture.detectChanges();

    const nameInput = el.querySelector(
      '[data-testid="campaign-name-input"]',
    ) as HTMLInputElement;
    const cpcInput = el.querySelector(
      '[data-testid="campaign-cpc-input"]',
    ) as HTMLInputElement;
    const budgetInput = el.querySelector(
      '[data-testid="campaign-budget-input"]',
    ) as HTMLInputElement;
    nameInput.value = 'Ramadan Flash';
    nameInput.dispatchEvent(new Event('input'));
    cpcInput.value = '2.50';
    cpcInput.dispatchEvent(new Event('input'));
    budgetInput.value = '150.00';
    budgetInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="create-campaign-btn"]',
    )?.click();
    fixture.detectChanges();

    const createReq = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/campaigns`,
    );
    expect(createReq.request.method).toBe('POST');
    createReq.flush({
      campaignId: '0195f1a2-0000-7000-8000-000000000499',
      storeId: STORE_ID,
      name: 'Ramadan Flash',
      status: 'Draft',
      maxCpcMinorUnits: 250,
      dailyBudgetLimitMinorUnits: 15_000,
      dailyBudgetSpentMinorUnits: 0,
      currencyCode: 'EGP',
      budgetDate: '2026-12-21',
      scheduleStartsAt: null,
      scheduleEndsAt: null,
    });
    fixture.detectChanges();

    el.querySelector<HTMLButtonElement>(
      `[data-testid="edit-controls-${CAMPAIGN_ID}"]`,
    )?.click();
    fixture.detectChanges();

    const editCpc = el.querySelector(
      '[data-testid="edit-cpc-input"]',
    ) as HTMLInputElement;
    editCpc.value = '3.00';
    editCpc.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      `[data-testid="save-controls-${CAMPAIGN_ID}"]`,
    )?.click();
    fixture.detectChanges();

    const putReq = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/campaigns/${CAMPAIGN_ID}/controls`,
    );
    expect(putReq.request.method).toBe('PUT');
    expect(putReq.request.body).toEqual({
      maxCpcMinorUnits: 300,
      dailyBudgetLimitMinorUnits: 10_000,
    });
    putReq.flush({ ...CAMPAIGNS[0], maxCpcMinorUnits: 300 });
    fixture.detectChanges();
    expect(
      el.querySelector('[data-testid="status-banner"]')?.textContent,
    ).toContain('updated');
  });

  it('handles topUpWallet redirectUrl safely for https:// URLs and ignores unsafe URLs', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const topUpInput = el.querySelector(
      '[data-testid="topup-amount-input"]',
    ) as HTMLInputElement;
    topUpInput.value = '150.00';
    topUpInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="topup-submit"]',
    )?.click();
    fixture.detectChanges();

    const req1 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    req1.flush({
      topUpId: 't-redir-1',
      paymentIntentId: 'p-redir-1',
      amountMinorUnits: 15_000,
      currencyCode: 'EGP',
      clientToken: null,
      redirectUrl: 'https://accept.paymob.com/3ds/topup?id=1',
    });
    fixture.detectChanges();

    expect(navigatedUrls).toEqual(['https://accept.paymob.com/3ds/topup?id=1']);
    const redirectLink = el.querySelector<HTMLAnchorElement>(
      '[data-testid="topup-redirect-link"]',
    );
    expect(redirectLink).not.toBeNull();
    expect(redirectLink?.getAttribute('href')).toBe(
      'https://accept.paymob.com/3ds/topup?id=1',
    );

    // Unsafe javascript: URL must be ignored
    topUpInput.value = '50.00';
    topUpInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="topup-submit"]',
    )?.click();
    fixture.detectChanges();

    const req2 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    req2.flush({
      topUpId: 't-redir-2',
      paymentIntentId: 'p-redir-2',
      amountMinorUnits: 5_000,
      currencyCode: 'EGP',
      clientToken: null,
      redirectUrl: 'javascript:alert(1)',
    });
    fixture.detectChanges();

    expect(navigatedUrls).toEqual(['https://accept.paymob.com/3ds/topup?id=1']);
    expect(el.querySelector('[data-testid="topup-redirect-link"]')).toBeNull();

    // Non-HTTPS http: redirect URL must also be rejected
    topUpInput.value = '60.00';
    topUpInput.dispatchEvent(new Event('input'));
    el.querySelector<HTMLButtonElement>(
      '[data-testid="topup-submit"]',
    )?.click();
    fixture.detectChanges();
    httpTesting
      .expectOne(`/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`)
      .flush({
        topUpId: 't-redir-3',
        paymentIntentId: 'p-redir-3',
        amountMinorUnits: 6_000,
        currencyCode: 'EGP',
        clientToken: null,
        redirectUrl: 'http://accept.paymob.com/insecure',
      });
    fixture.detectChanges();
    expect(navigatedUrls).toEqual(['https://accept.paymob.com/3ds/topup?id=1']);
    expect(el.querySelector('[data-testid="topup-redirect-link"]')).toBeNull();
  });

  it('reuses Idempotency-Key across 503/409 retries for topUp, transfer, and bookPlacement and rotates after success or payload edit', () => {
    const fixture = TestBed.createComponent(AdsManagerComponent);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();
    const cmp = fixture.componentInstance;

    // 1. topUpWallet: 503 retry keeps key, payload edit rotates key, success rotates key
    cmp.topUpAmount.set('100.00');
    cmp.submitTopUp();
    const t1 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    const key1 = t1.request.headers.get('Idempotency-Key');
    t1.flush(
      { title: 'Unavailable' },
      { status: 503, statusText: 'Service Unavailable' },
    );

    cmp.submitTopUp();
    const t2 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    expect(t2.request.headers.get('Idempotency-Key')).toBe(key1);
    t2.flush({ title: 'Conflict' }, { status: 409, statusText: 'Conflict' });

    cmp.topUpAmount.set('120.00');
    cmp.submitTopUp();
    const t3 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    const keyEdited = t3.request.headers.get('Idempotency-Key');
    expect(keyEdited).not.toBe(key1);
    t3.flush({
      topUpId: 't1',
      paymentIntentId: 'p1',
      amountMinorUnits: 12_000,
      currencyCode: 'EGP',
      clientToken: null,
      redirectUrl: null,
    });

    cmp.topUpAmount.set('120.00');
    cmp.submitTopUp();
    const t4 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/top-ups`,
    );
    expect(t4.request.headers.get('Idempotency-Key')).not.toBe(keyEdited);
    t4.flush({
      topUpId: 't2',
      paymentIntentId: 'p2',
      amountMinorUnits: 12_000,
      currencyCode: 'EGP',
      clientToken: null,
      redirectUrl: null,
    });

    // 2. transferFromSalesBalance: 503 retry keeps key
    cmp.transferAmount.set('50.00');
    cmp.submitTransfer();
    const tr1 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/transfers`,
    );
    const trKey = tr1.request.headers.get('Idempotency-Key');
    tr1.flush(
      { title: 'Unavailable' },
      { status: 503, statusText: 'Service Unavailable' },
    );

    cmp.submitTransfer();
    const tr2 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/wallet/transfers`,
    );
    expect(tr2.request.headers.get('Idempotency-Key')).toBe(trKey);
    tr2.flush({
      walletId: 'w1',
      entryId: 'e1',
      newBalanceMinorUnits: 50_000,
      currencyCode: 'EGP',
      reference: 'ref',
    });

    // 3. bookPlacement: 409 retry keeps key
    cmp.bookingStart.set('2026-12-22');
    cmp.bookingEnd.set('2026-12-24');
    cmp.submitBooking();
    const b1 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/placements/bookings`,
    );
    const bKey = b1.request.headers.get('Idempotency-Key');
    b1.flush({ title: 'Conflict' }, { status: 409, statusText: 'Conflict' });

    cmp.submitBooking();
    const b2 = httpTesting.expectOne(
      `/bff/api/v1/ads/stores/${STORE_ID}/placements/bookings`,
    );
    expect(b2.request.headers.get('Idempotency-Key')).toBe(bKey);
    b2.flush({
      bookingId: 'bk1',
      slotId: SLOT_ID,
      storeId: STORE_ID,
      startsAt: '2026-12-22T00:00:00Z',
      endsAt: '2026-12-25T00:00:00Z',
      totalFeeMinorUnits: 75_000,
      currencyCode: 'EGP',
      walletBalanceAfterMinorUnits: 0,
    });
  });
});
