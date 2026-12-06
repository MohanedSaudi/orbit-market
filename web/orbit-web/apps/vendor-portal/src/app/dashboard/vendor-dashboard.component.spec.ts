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
import {
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import { VendorDashboardResponse } from './vendor-dashboard.models';
import { VendorDashboardComponent } from './vendor-dashboard.component';

const STORE_ID = '0195f1a2-0000-7000-8000-000000000010';

const DASHBOARD_RESPONSE: VendorDashboardResponse = {
  storeId: STORE_ID,
  currencyCode: 'EGP',
  fromDate: '2026-12-01',
  toDate: '2026-12-06',
  todaySales: {
    completedOrderCount: 4,
    cancelledOrderCount: 1,
    grossSalesMinorUnits: 450000,
    cancelledMinorUnits: 50000,
    commissionMinorUnits: 40000,
    escrowReleasedMinorUnits: 360000,
    netSalesMinorUnits: 360000,
  },
  periodSales: {
    completedOrderCount: 24,
    cancelledOrderCount: 2,
    grossSalesMinorUnits: 2450000,
    cancelledMinorUnits: 150000,
    commissionMinorUnits: 230000,
    escrowReleasedMinorUnits: 1800000,
    netSalesMinorUnits: 2070000,
  },
  dailySales: [
    {
      saleDate: '2026-12-06',
      completedOrderCount: 4,
      cancelledOrderCount: 1,
      grossSalesMinorUnits: 450000,
      cancelledMinorUnits: 50000,
      commissionMinorUnits: 40000,
      escrowReleasedMinorUnits: 360000,
      netSalesMinorUnits: 360000,
    },
  ],
  payoutForecast: {
    currencyCode: 'EGP',
    availableForPayoutMinorUnits: 1250000,
    pendingEscrowMinorUnits: 550000,
    projectedNextPayoutMinorUnits: 1800000,
    balanceAsOfUtc: '2026-12-06T20:14:30Z',
  },
  asOfUtc: '2026-12-06T20:15:00Z',
  maxStalenessSeconds: 60,
  isFresh: true,
};

describe('VendorDashboardComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [VendorDashboardComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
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

  it('loads sales totals, payout forecast, and as_of timestamp in EN LTR and switches cleanly to AR RTL', () => {
    const fixture = TestBed.createComponent(VendorDashboardComponent);
    fixture.detectChanges();

    const req = httpTesting.expectOne(
      `/bff/api/v1/reporting/vendors/${STORE_ID}/dashboard?currency=EGP`,
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.headers.get('X-CSRF')).toBe('1');
    req.flush(DASHBOARD_RESPONSE);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const page = el.querySelector('.vendor-dashboard-page') as HTMLElement;
    expect(page.getAttribute('dir')).toBe('ltr');

    const asOf = el.querySelector('[data-testid="dashboard-as-of"]');
    expect(asOf?.querySelector('time')?.getAttribute('datetime')).toBe(
      '2026-12-06T20:15:00Z',
    );
    expect(asOf?.textContent).toContain('Fresh');

    const todayCard = el.querySelector('[data-testid="today-sales-card"]');
    expect(todayCard?.textContent).toContain('4,500.00');

    const forecastCard = el.querySelector(
      '[data-testid="payout-forecast-card"]',
    );
    expect(forecastCard?.textContent).toContain('12,500.00');
    expect(forecastCard?.textContent).toContain('18,000.00');
    expect(forecastCard?.querySelector('time')?.getAttribute('datetime')).toBe(
      '2026-12-06T20:14:30Z',
    );

    const rows = el.querySelectorAll('[data-testid="daily-sales-row"]');
    expect(rows.length).toBe(1);
    expect(rows[0]?.textContent).toContain('2026-12-06');

    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    expect(page.getAttribute('dir')).toBe('rtl');
    expect(el.textContent).toContain('لوحة مبيعات البائع');
    expect(el.textContent).toContain('توقع التحويل');
    expect(asOf?.textContent).toContain('محدث');
  });

  it('displays stale badge when isFresh is false and shows ProblemDetails errors', () => {
    const fixture = TestBed.createComponent(VendorDashboardComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne(
        `/bff/api/v1/reporting/vendors/${STORE_ID}/dashboard?currency=EGP`,
      )
      .flush({ ...DASHBOARD_RESPONSE, isFresh: false });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(
      el.querySelector('[data-testid="dashboard-as-of"]')?.textContent,
    ).toContain('Stale');

    const refreshBtn = el.querySelector(
      '[data-testid="dashboard-refresh-btn"]',
    ) as HTMLButtonElement;
    refreshBtn.click();

    httpTesting
      .expectOne(
        `/bff/api/v1/reporting/vendors/${STORE_ID}/dashboard?currency=EGP`,
      )
      .flush(
        {
          title: 'Forbidden',
          status: 403,
          detail: 'Caller is not an active member of this store.',
        },
        { status: 403, statusText: 'Forbidden' },
      );
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="dashboard-error"]')?.textContent,
    ).toContain('Caller is not an active member');
  });
});
