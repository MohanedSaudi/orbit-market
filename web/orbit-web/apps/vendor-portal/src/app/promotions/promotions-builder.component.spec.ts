import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { LocaleService } from '@orbit-web/shared/i18n';
import { CouponBuilderComponent } from './coupon-builder.component';
import { PlatformCampaignsComponent } from './platform-campaigns.component';
import { PromotionsBuilderComponent } from './promotions-builder.component';

describe('Promotions, Coupons & Campaigns Builders', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [
        PromotionsBuilderComponent,
        CouponBuilderComponent,
        PlatformCampaignsComponent,
      ],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  describe('PromotionsBuilderComponent', () => {
    let fixture: ComponentFixture<PromotionsBuilderComponent>;
    let component: PromotionsBuilderComponent;

    beforeEach(() => {
      fixture = TestBed.createComponent(PromotionsBuilderComponent);
      component = fixture.componentInstance;
      fixture.componentRef.setInput('storeId', 'store-123');
      fixture.detectChanges();
    });

    it('renders in ar-EG RTL by default and switches to en LTR', () => {
      const root = fixture.nativeElement.querySelector(
        '[data-testid="promotions-builder"]',
      ) as HTMLElement;
      expect(root.getAttribute('dir')).toBe('rtl');
      expect(root.textContent).toContain('منشئ العرض الترويجي');

      localeService.setLocale('en');
      fixture.detectChanges();

      expect(root.getAttribute('dir')).toBe('ltr');
      expect(root.textContent).toContain('Promotion Builder');
    });

    it('computes live BOGO (Buy 1 Get 1) and 2nd-at-50% (MultiBuy) previews accurately', () => {
      // BOGO: 4 items at 250 EGP -> 2 free -> 500 EGP discount, 500 EGP final
      component.discountKind.set('BuyXGetY');
      component.buyQuantity.set('1');
      component.getQuantity.set('1');
      component.previewUnitPriceEgp.set('250.00');
      component.previewQuantity.set('4');

      expect(component.previewResult().originalMinorUnits).toBe(100000);
      expect(component.previewResult().discountMinorUnits).toBe(50000);
      expect(component.previewResult().finalMinorUnits).toBe(50000);

      // 2nd at 50%: 2 shirts at 500 EGP -> 250 EGP discount, 750 EGP final
      component.discountKind.set('MultiBuy');
      component.buyQuantity.set('2');
      component.getQuantity.set('1');
      component.percentage.set('50');
      component.previewUnitPriceEgp.set('500.00');
      component.previewQuantity.set('2');

      expect(component.previewResult().originalMinorUnits).toBe(100000);
      expect(component.previewResult().discountMinorUnits).toBe(25000);
      expect(component.previewResult().finalMinorUnits).toBe(75000);
    });

    it('validates required fields before submitting', () => {
      localeService.setLocale('en');
      component.name.set('');
      component.targetSkusText.set('');
      component.submit();
      fixture.detectChanges();

      const errorEl = fixture.nativeElement.querySelector(
        '[data-testid="promotion-error"]',
      ) as HTMLElement;
      expect(errorEl.textContent).toContain('Promotion name is required.');
    });

    it('submits a valid 2nd-at-50% promotion to POST /bff/api/v1/pricing/promotions', () => {
      component.name.set('2nd Shirt 50% Off');
      component.discountKind.set('MultiBuy');
      component.stage.set('Item');
      component.stackingGroup.set('Stackable');
      component.priority.set('10');
      component.percentage.set('50');
      component.buyQuantity.set('2');
      component.getQuantity.set('1');
      component.budgetCapEgp.set('500.00');
      component.startsAt.set('2026-06-01T00:00');
      component.endsAt.set('2026-06-30T23:59');
      component.targetSkusText.set('sku-1, sku-2');
      component.allowsCouponStacking.set(true);

      let emittedId: string | undefined;
      component.created.subscribe((promo) => {
        emittedId = promo.promotionId;
      });

      component.submit();

      const req = httpTesting.expectOne('/bff/api/v1/pricing/promotions');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toMatchObject({
        storeId: 'store-123',
        name: '2nd Shirt 50% Off',
        stage: 'Item',
        stackingGroup: 'Stackable',
        totalBudgetMinorUnits: 50000,
        allowsCouponStacking: true,
        rule: {
          discountKind: 'MultiBuy',
          percentage: 50,
          buyQuantity: 2,
          getQuantity: 1,
          funding: 'Vendor',
          targetSkuIds: ['sku-1', 'sku-2'],
        },
      });
      req.flush({
        promotionId: 'promo-100',
        ...req.request.body,
        campaignId: null,
        spentBudgetMinorUnits: 0,
        isActive: true,
        expiredAt: null,
        createdAt: '2026-06-01T00:00:00Z',
        updatedAt: '2026-06-01T00:00:00Z',
      });

      expect(emittedId).toBe('promo-100');
    });

    it('renders ProblemDetails inline errors for Pricing.Promotion.PlatformSubsidyNotPermitted and Pricing.Promotion.UnauthorizedSkuScope', () => {
      localeService.setLocale('en');
      component.name.set('Summer Sale');
      component.discountKind.set('Percentage');
      component.percentage.set('15');
      component.startsAt.set('2026-06-01T00:00');
      component.endsAt.set('2026-06-30T23:59');
      component.targetSkusText.set('sku-foreign');

      component.submit();
      const req1 = httpTesting.expectOne('/bff/api/v1/pricing/promotions');
      req1.flush(
        {
          title: 'Forbidden',
          status: 403,
          code: 'Pricing.Promotion.UnauthorizedSkuScope',
          detail: 'SKU does not belong to store',
        },
        { status: 403, statusText: 'Forbidden' },
      );
      fixture.detectChanges();

      let errorEl = fixture.nativeElement.querySelector(
        '[data-testid="promotion-error"]',
      ) as HTMLElement;
      expect(errorEl.textContent).toContain(
        'One or more selected SKUs do not belong to your store.',
      );

      component.submit();
      const req2 = httpTesting.expectOne('/bff/api/v1/pricing/promotions');
      req2.flush(
        {
          title: 'Forbidden',
          status: 403,
          code: 'Pricing.Promotion.PlatformSubsidyNotPermitted',
        },
        { status: 403, statusText: 'Forbidden' },
      );
      fixture.detectChanges();

      errorEl = fixture.nativeElement.querySelector(
        '[data-testid="promotion-error"]',
      ) as HTMLElement;
      expect(errorEl.textContent).toContain(
        'Platform subsidy is not permitted; promotion must be vendor-funded.',
      );
    });
  });

  describe('CouponBuilderComponent', () => {
    let fixture: ComponentFixture<CouponBuilderComponent>;
    let component: CouponBuilderComponent;

    beforeEach(() => {
      fixture = TestBed.createComponent(CouponBuilderComponent);
      component = fixture.componentInstance;
      fixture.componentRef.setInput('storeId', 'store-123');
      fixture.detectChanges();
    });

    it('enforces min basket and max discount cap in live coupon preview', () => {
      component.discountKind.set('Percentage');
      component.percentage.set('20');
      component.maxDiscountEgp.set('200.00');
      component.minBasketEgp.set('500.00');

      // Basket 400 -> min basket not met
      component.previewBasketEgp.set('400.00');
      expect(component.previewResult().minBasketNotMet).toBe(true);
      expect(component.previewResult().discountMinorUnits).toBe(0);

      // Basket 2000 -> 20% = 400, capped at 200
      component.previewBasketEgp.set('2000.00');
      expect(component.previewResult().minBasketNotMet).toBe(false);
      expect(component.previewResult().discountMinorUnits).toBe(20000);
      expect(component.previewResult().finalMinorUnits).toBe(180000);
    });

    it('submits a capped coupon to POST /bff/api/v1/pricing/coupons', () => {
      component.code.set('SAVE20');
      component.discountKind.set('Percentage');
      component.percentage.set('20');
      component.maxDiscountEgp.set('200.00');
      component.minBasketEgp.set('500.00');
      component.globalCap.set('1000');
      component.perUserLimit.set('2');
      component.startsAt.set('2026-06-01T00:00');
      component.endsAt.set('2026-06-30T23:59');

      component.submit();

      const req = httpTesting.expectOne('/bff/api/v1/pricing/coupons');
      expect(req.request.method).toBe('POST');
      expect(req.request.body).toMatchObject({
        storeId: 'store-123',
        code: 'SAVE20',
        discountKind: 'Percentage',
        percentage: 20,
        maxDiscountMinorUnits: 20000,
        minimumBasketMinorUnits: 50000,
        globalCap: 1000,
        perUserLimit: 2,
      });
      req.flush({
        couponId: 'coupon-1',
        ...req.request.body,
        usedCount: 0,
        isActive: true,
        createdAt: '2026-06-01T00:00:00Z',
        updatedAt: '2026-06-01T00:00:00Z',
      });
    });
  });

  describe('PlatformCampaignsComponent', () => {
    let fixture: ComponentFixture<PlatformCampaignsComponent>;
    let component: PlatformCampaignsComponent;

    beforeEach(() => {
      fixture = TestBed.createComponent(PlatformCampaignsComponent);
      component = fixture.componentInstance;
      fixture.componentRef.setInput('storeId', 'store-123');
      fixture.detectChanges();
    });

    it('loads active campaigns, opts in via POST /opt-in, and handles Pricing.Campaign.WindowExceeded', () => {
      localeService.setLocale('en');
      const listReq = httpTesting.expectOne(
        (r) =>
          r.url === '/bff/api/v1/pricing/campaigns' &&
          r.params.get('activeOnly') === 'true',
      );
      listReq.flush([
        {
          campaignId: 'camp-1',
          name: 'White Friday',
          description: 'Annual sale',
          startsAt: '2026-11-20T00:00:00Z',
          endsAt: '2026-11-30T23:59:59Z',
          isActive: true,
          funding: 'Vendor',
          createdAt: '2026-10-01T00:00:00Z',
          updatedAt: '2026-10-01T00:00:00Z',
        },
      ]);
      fixture.detectChanges();

      expect(component.campaigns().length).toBe(1);
      component.openOptIn(component.campaigns()[0]);
      component.optInName.set('My Store White Friday');
      component.optInPercentage.set('25');
      component.optInBudgetEgp.set('2500.00');
      component.optInSkusText.set('sku-1, sku-2');

      component.submitOptIn();

      const optInReq = httpTesting.expectOne(
        '/bff/api/v1/pricing/campaigns/camp-1/opt-in',
      );
      expect(optInReq.request.method).toBe('POST');
      expect(optInReq.request.body).toMatchObject({
        storeId: 'store-123',
        name: 'My Store White Friday',
        totalBudgetMinorUnits: 250000,
        rule: {
          discountKind: 'Percentage',
          percentage: 25,
          funding: 'Vendor',
          targetSkuIds: ['sku-1', 'sku-2'],
        },
      });
      optInReq.flush(
        {
          title: 'Bad Request',
          status: 400,
          code: 'Pricing.Campaign.WindowExceeded',
        },
        { status: 400, statusText: 'Bad Request' },
      );
      fixture.detectChanges();

      const errorEl = fixture.nativeElement.querySelector(
        '[data-testid="opt-in-error"]',
      ) as HTMLElement;
      expect(errorEl.textContent).toContain(
        'Promotion dates exceed the allowed platform campaign window.',
      );
    });
  });
});
