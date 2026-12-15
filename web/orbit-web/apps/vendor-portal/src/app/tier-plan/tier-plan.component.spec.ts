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
import { TierPlanComponent } from './tier-plan.component';
import {
  calculateEffectiveCommissionRate,
  PlanSubscriptionDto,
  VendorTierPlanResponse,
} from './tier-plan.models';

const STORE_ID = '0195f1a2-0000-7000-8000-000000000042';

const TIER_PLAN_RESPONSE: VendorTierPlanResponse = {
  storeId: STORE_ID,
  currentTier: 'Silver',
  metrics: {
    windowStart: '2026-09-16T00:00:00Z',
    windowEnd: '2026-12-15T00:00:00Z',
    windowDays: 90,
    completedOrders: 320,
    cancelledOrders: 6,
    lateShipments: 8,
    faultyReturns: 7,
    averageRating: 4.5,
    cancellationRate: 0.0184,
    lateShipmentRate: 0.025,
    faultyReturnRate: 0.0219,
  },
  graceWarning: {
    pendingDowngradeTier: 'Bronze',
    qualifiedTier: 'Bronze',
    graceEndsAt: '2027-01-14T00:00:00Z',
    warningIssuedAt: '2026-12-14T00:00:00Z',
  },
  subscription: {
    storeId: STORE_ID,
    plan: 'Free',
    monthlyFeeMinorUnits: null,
    currencyCode: 'EGP',
    commissionReductionRate: 0,
    startedAt: null,
    currentPeriodEndsAt: null,
  },
  commission: {
    globalFloorRate: 0.03,
    categoryBaseRate: 0.1,
    tierReductionRate: 0.01,
    planReductionRate: 0,
    effectiveRate: 0.09,
  },
  proMonthlyFeeMinorUnits: 49900,
  proCurrencyCode: 'EGP',
  proCommissionReductionRate: 0.01,
};

const PRO_SUBSCRIPTION_RESPONSE: PlanSubscriptionDto = {
  storeId: STORE_ID,
  plan: 'Pro',
  monthlyFeeMinorUnits: 49900,
  currencyCode: 'EGP',
  commissionReductionRate: 0.01,
  startedAt: '2026-12-15T12:00:00Z',
  currentPeriodEndsAt: '2027-01-15T12:00:00Z',
};

describe('TierPlanComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [TierPlanComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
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

  it('loads 90d KPIs vs Silver/Gold thresholds, grace warning, and exact commission formula in EN and AR (RTL)', () => {
    const fixture = TestBed.createComponent(TierPlanComponent);
    fixture.detectChanges();

    const req = httpTesting.expectOne(
      `/bff/api/v1/vendors/stores/${STORE_ID}/tier-plan`,
    );
    expect(req.request.method).toBe('GET');
    req.flush(TIER_PLAN_RESPONSE);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.getAttribute('dir')).toBe('ltr');
    expect(
      el.querySelector('[data-testid="current-tier"]')?.textContent,
    ).toContain('Silver');
    expect(
      el.querySelector('[data-testid="grace-warning"]')?.textContent,
    ).toContain('Downgrade Grace-Month Warning');
    expect(
      el.querySelector('[data-testid="kpi-table"]')?.textContent,
    ).toContain('320');
    expect(
      el.querySelector('[data-testid="commission-formula"]')?.textContent,
    ).toContain(
      'EffectiveRate = max(GlobalFloorRate, CategoryBaseRate - TierReductionRate - PlanReductionRate)',
    );
    expect(
      el.querySelector('[data-testid="effective-rate"]')?.textContent,
    ).toContain('9.0%');

    localeService.setLocale('ar-EG');
    fixture.detectChanges();
    expect(el.getAttribute('dir')).toBe('rtl');
    expect(
      el.querySelector('[data-testid="grace-warning"]')?.textContent,
    ).toContain('تنبيه فترة السماح');
  });

  it('hides grace warning when graceWarning is null and clamps effective commission to global floor', () => {
    expect(calculateEffectiveCommissionRate(0.04, 0.02, 0.01, 0.03)).toBe(0.03);

    const fixture = TestBed.createComponent(TierPlanComponent);
    fixture.detectChanges();

    const req = httpTesting.expectOne(
      `/bff/api/v1/vendors/stores/${STORE_ID}/tier-plan`,
    );
    req.flush({ ...TIER_PLAN_RESPONSE, graceWarning: null });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="grace-warning"]')).toBeNull();
  });

  it('subscribes to Pro plan and updates effective commission rate', () => {
    const fixture = TestBed.createComponent(TierPlanComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne(`/bff/api/v1/vendors/stores/${STORE_ID}/tier-plan`)
      .flush(TIER_PLAN_RESPONSE);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const subscribeBtn = el.querySelector(
      '[data-testid="subscribe-pro-btn"]',
    ) as HTMLButtonElement;
    expect(subscribeBtn).not.toBeNull();
    subscribeBtn.click();
    fixture.detectChanges();

    const postReq = httpTesting.expectOne(
      `/bff/api/v1/vendors/stores/${STORE_ID}/plan/pro`,
    );
    expect(postReq.request.method).toBe('POST');
    postReq.flush(PRO_SUBSCRIPTION_RESPONSE);
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="effective-rate"]')?.textContent,
    ).toContain('8.0%');
    expect(
      el.querySelector('[data-testid="subscribe-success"]')?.textContent,
    ).toContain('Pro plan activated');
  });

  it('displays ProblemDetails error when Pro plan subscription fails', () => {
    const fixture = TestBed.createComponent(TierPlanComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne(`/bff/api/v1/vendors/stores/${STORE_ID}/tier-plan`)
      .flush(TIER_PLAN_RESPONSE);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    (
      el.querySelector('[data-testid="subscribe-pro-btn"]') as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    httpTesting
      .expectOne(`/bff/api/v1/vendors/stores/${STORE_ID}/plan/pro`)
      .flush(
        {
          title: 'Conflict',
          status: 409,
          detail: 'Store is already subscribed to Pro plan.',
        },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="error-banner"]')?.textContent,
    ).toContain('Store is already subscribed to Pro plan.');
  });
});
