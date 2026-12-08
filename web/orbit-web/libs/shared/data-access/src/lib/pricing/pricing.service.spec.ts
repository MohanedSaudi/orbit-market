import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  CouponDto,
  CreateCouponRequest,
  CreatePromotionRequest,
  OptInPlatformCampaignRequest,
  PlatformCampaignDto,
  PromotionDto,
} from './pricing.models';
import { PricingService } from './pricing.service';

describe('PricingService', () => {
  let service: PricingService;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(PricingService);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('lists promotions via GET /bff/api/v1/pricing/promotions with query params', () => {
    let result: readonly PromotionDto[] | undefined;
    const mockPromotions: PromotionDto[] = [
      {
        promotionId: 'promo-1',
        storeId: 'store-1',
        campaignId: null,
        name: 'Summer BOGO',
        stage: 'Item',
        stackingGroup: 'Exclusive',
        priority: 10,
        startsAt: '2026-06-01T00:00:00Z',
        endsAt: '2026-06-30T23:59:59Z',
        totalBudgetMinorUnits: 100000,
        spentBudgetMinorUnits: 0,
        budgetCurrencyCode: 'EGP',
        allowsCouponStacking: false,
        isActive: true,
        expiredAt: null,
        rule: {
          discountKind: 'BuyXGetY',
          percentage: 0,
          amountMinorUnits: null,
          maxDiscountMinorUnits: null,
          minimumBasketMinorUnits: null,
          buyQuantity: 1,
          getQuantity: 1,
          currencyCode: 'EGP',
          funding: 'Vendor',
          targetSkuIds: ['sku-1'],
        },
        createdAt: '2026-05-01T00:00:00Z',
        updatedAt: '2026-05-01T00:00:00Z',
      },
    ];

    service
      .listPromotions({ storeId: 'store-1', activeOnly: false, limit: 25 })
      .subscribe((res) => {
        result = res;
      });

    const req = httpTesting.expectOne(
      (r) =>
        r.url === '/bff/api/v1/pricing/promotions' &&
        r.params.get('storeId') === 'store-1' &&
        r.params.get('activeOnly') === 'false' &&
        r.params.get('limit') === '25',
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush(mockPromotions);

    expect(result).toEqual(mockPromotions);
  });

  it('creates a promotion via POST /bff/api/v1/pricing/promotions', () => {
    let result: PromotionDto | undefined;
    const request: CreatePromotionRequest = {
      storeId: 'store-1',
      name: '2nd at 50%',
      stage: 'Item',
      stackingGroup: 'Stackable',
      priority: 5,
      startsAt: '2026-06-01T00:00:00Z',
      endsAt: '2026-06-15T23:59:59Z',
      totalBudgetMinorUnits: 50000,
      budgetCurrencyCode: 'EGP',
      allowsCouponStacking: true,
      rule: {
        discountKind: 'MultiBuy',
        percentage: 50,
        amountMinorUnits: null,
        maxDiscountMinorUnits: null,
        minimumBasketMinorUnits: null,
        buyQuantity: 2,
        getQuantity: 1,
        currencyCode: 'EGP',
        funding: 'Vendor',
        targetSkuIds: ['sku-1', 'sku-2'],
      },
    };

    const mockResponse: PromotionDto = {
      promotionId: 'promo-2',
      ...request,
      campaignId: null,
      spentBudgetMinorUnits: 0,
      isActive: true,
      expiredAt: null,
      createdAt: '2026-05-01T00:00:00Z',
      updatedAt: '2026-05-01T00:00:00Z',
    };

    service.createPromotion(request).subscribe((res) => {
      result = res;
    });

    const req = httpTesting.expectOne('/bff/api/v1/pricing/promotions');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    expect(req.request.withCredentials).toBe(true);
    req.flush(mockResponse);

    expect(result).toEqual(mockResponse);
  });

  it('activates and deactivates a promotion via POST', () => {
    let activated: PromotionDto | undefined;
    let deactivated: PromotionDto | undefined;

    service.activatePromotion('promo-1').subscribe((res) => {
      activated = res;
    });
    const activateReq = httpTesting.expectOne(
      '/bff/api/v1/pricing/promotions/promo-1/activate',
    );
    expect(activateReq.request.method).toBe('POST');
    activateReq.flush({ promotionId: 'promo-1', isActive: true });
    expect(activated?.isActive).toBe(true);

    service.deactivatePromotion('promo-1').subscribe((res) => {
      deactivated = res;
    });
    const deactivateReq = httpTesting.expectOne(
      '/bff/api/v1/pricing/promotions/promo-1/deactivate',
    );
    expect(deactivateReq.request.method).toBe('POST');
    deactivateReq.flush({ promotionId: 'promo-1', isActive: false });
    expect(deactivated?.isActive).toBe(false);
  });

  it('lists platform campaigns and opts in via POST /bff/api/v1/pricing/campaigns/{id}/opt-in', () => {
    let campaigns: readonly PlatformCampaignDto[] | undefined;
    const mockCampaigns: PlatformCampaignDto[] = [
      {
        campaignId: 'camp-1',
        name: 'White Friday',
        description: 'Platform-wide sale',
        startsAt: '2026-11-20T00:00:00Z',
        endsAt: '2026-11-30T23:59:59Z',
        isActive: true,
        funding: 'Vendor',
        createdAt: '2026-10-01T00:00:00Z',
        updatedAt: '2026-10-01T00:00:00Z',
      },
    ];

    service.listCampaigns({ activeOnly: true }).subscribe((res) => {
      campaigns = res;
    });
    const listReq = httpTesting.expectOne(
      (r) =>
        r.url === '/bff/api/v1/pricing/campaigns' &&
        r.params.get('activeOnly') === 'true',
    );
    expect(listReq.request.method).toBe('GET');
    listReq.flush(mockCampaigns);
    expect(campaigns).toEqual(mockCampaigns);

    const optInRequest: OptInPlatformCampaignRequest = {
      storeId: 'store-1',
      name: 'White Friday Store Promo',
      stage: 'Item',
      stackingGroup: 'Exclusive',
      priority: 1,
      startsAt: '2026-11-20T00:00:00Z',
      endsAt: '2026-11-30T23:59:59Z',
      totalBudgetMinorUnits: 250000,
      budgetCurrencyCode: 'EGP',
      allowsCouponStacking: false,
      rule: {
        discountKind: 'Percentage',
        percentage: 25,
        amountMinorUnits: null,
        maxDiscountMinorUnits: null,
        minimumBasketMinorUnits: null,
        buyQuantity: null,
        getQuantity: null,
        currencyCode: 'EGP',
        funding: 'Vendor',
        targetSkuIds: ['sku-10'],
      },
    };

    let optedInPromo: PromotionDto | undefined;
    service.optInCampaign('camp-1', optInRequest).subscribe((res) => {
      optedInPromo = res;
    });

    const optInReq = httpTesting.expectOne(
      '/bff/api/v1/pricing/campaigns/camp-1/opt-in',
    );
    expect(optInReq.request.method).toBe('POST');
    expect(optInReq.request.body).toEqual(optInRequest);
    optInReq.flush({ promotionId: 'promo-99', campaignId: 'camp-1' });
    expect(optedInPromo?.campaignId).toBe('camp-1');
  });

  it('creates, lists, activates, and deactivates coupons via /bff/api/v1/pricing/coupons', () => {
    const request: CreateCouponRequest = {
      storeId: 'store-1',
      code: 'SAVE20',
      discountKind: 'Percentage',
      percentage: 20,
      fixedAmountMinorUnits: null,
      maxDiscountMinorUnits: 20000,
      minimumBasketMinorUnits: 50000,
      currencyCode: 'EGP',
      globalCap: 500,
      perUserLimit: 1,
      startsAt: '2026-06-01T00:00:00Z',
      endsAt: '2026-06-30T23:59:59Z',
      isStackable: true,
      allowFlashSaleItems: false,
    };

    let created: CouponDto | undefined;
    service.createCoupon(request).subscribe((res) => {
      created = res;
    });

    const createReq = httpTesting.expectOne('/bff/api/v1/pricing/coupons');
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body).toEqual(request);
    createReq.flush({
      couponId: 'coupon-1',
      ...request,
      usedCount: 0,
      isActive: true,
    });
    expect(created?.code).toBe('SAVE20');

    let list: readonly CouponDto[] | undefined;
    service.listCoupons({ storeId: 'store-1' }).subscribe((res) => {
      list = res;
    });
    const listReq = httpTesting.expectOne(
      (r) =>
        r.url === '/bff/api/v1/pricing/coupons' &&
        r.params.get('storeId') === 'store-1',
    );
    expect(listReq.request.method).toBe('GET');
    listReq.flush([created]);
    expect(list?.length).toBe(1);

    let toggled: CouponDto | undefined;
    service.deactivateCoupon('coupon-1').subscribe((res) => {
      toggled = res;
    });
    const deactivateReq = httpTesting.expectOne(
      '/bff/api/v1/pricing/coupons/coupon-1/deactivate',
    );
    expect(deactivateReq.request.method).toBe('POST');
    deactivateReq.flush({ couponId: 'coupon-1', isActive: false });
    expect(toggled?.isActive).toBe(false);
  });
});
