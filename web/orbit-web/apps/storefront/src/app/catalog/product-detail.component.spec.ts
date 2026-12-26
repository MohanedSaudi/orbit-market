import { DOCUMENT } from '@angular/common';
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
import { PromotionDto } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { of } from 'rxjs';
import { GetListingDetailsResponse } from './catalog.models';
import { ProductDetailComponent } from './product-detail.component';

const LISTING_ID = 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa';

const MOCK_PDP_RESPONSE: GetListingDetailsResponse = {
  listing: {
    listingId: LISTING_ID,
    storeId: '33333333-3333-7333-8333-333333333333',
    storeName: 'Nile Tech Store',
    storeNameAr: 'متجر النيل للتقنية',
    categoryId: '22222222-2222-7222-8222-222222222222',
    categoryName: { ar: 'هواتف ذكية', en: 'Smartphones' },
    categorySlug: 'smartphones',
    title: { ar: 'هاتف أوربت برو', en: 'Orbit Pro Phone' },
    description: {
      ar: 'هاتف ذكي بشاشة أوليد وكاميرا احترافية.',
      en: 'Smartphone with OLED display and pro camera.',
    },
    slug: 'orbit-pro-phone',
    brand: 'Orbit',
    minPriceMinor: 1599900,
    currency: 'EGP',
    inStock: true,
    totalAvailableQuantity: 7,
    ratingAverage: 4.8,
    ratingCount: 42,
    publishedAt: '2026-11-30T10:00:00Z',
    attributes: { warranty: '12 Months' },
    variants: [
      {
        variantId: '44444444-4444-7444-8444-444444444441',
        sku: 'ORB-PRO-128-BLK',
        title: { ar: '128 جيجا - أسود', en: '128GB - Black' },
        attributes: { storage: '128GB', color: 'Black' },
        displayPriceMinor: 1599900,
        currency: 'EGP',
        availableQuantity: 7,
        inStock: true,
        isActive: true,
      },
      {
        variantId: '44444444-4444-7444-8444-444444444442',
        sku: 'ORB-PRO-256-SLV',
        title: { ar: '256 جيجا - فضي', en: '256GB - Silver' },
        attributes: { storage: '256GB', color: 'Silver' },
        displayPriceMinor: 1849900,
        currency: 'EGP',
        availableQuantity: 0,
        inStock: false,
        isActive: true,
      },
    ],
    media: [
      {
        id: '55555555-5555-7555-8555-555555555551',
        storageKey: 'products/orbit-pro.webp',
        contentType: 'image/webp',
        altText: 'Orbit Pro Phone front view',
        displayOrder: 0,
        isPrimary: true,
      },
    ],
  },
};

describe('ProductDetailComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;
  let doc: Document;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ProductDetailComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        {
          provide: ActivatedRoute,
          useValue: {
            paramMap: of(convertToParamMap({ listingId: LISTING_ID })),
          },
        },
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
    doc = TestBed.inject(DOCUMENT);
    localeService.setLocale('ar-EG');
  });

  afterEach(() => {
    httpTesting.verify();
  });

  function flushActivePromotions(
    promotions: readonly PromotionDto[] = [],
  ): void {
    const promoReq = httpTesting.expectOne(
      (r) =>
        r.method === 'GET' &&
        r.url === '/bff/api/v1/pricing/promotions' &&
        r.params.get('activeOnly') === 'true',
    );
    promoReq.flush(promotions);
  }

  it('loads PDP from GET /bff/api/v1/catalog/listings/{id} and renders EGP VAT-inclusive price and stock availability', async () => {
    const fixture = TestBed.createComponent(ProductDetailComponent);
    fixture.detectChanges();

    flushActivePromotions();
    const req = httpTesting.expectOne(
      `/bff/api/v1/catalog/listings/${LISTING_ID}`,
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush(MOCK_PDP_RESPONSE);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(el.textContent).toContain('هاتف أوربت برو');
    expect(el.textContent).toContain('متجر النيل للتقنية');
    expect(el.textContent).toContain('متوفر في المخزون');
    expect(el.textContent).toContain('شامل ضريبة القيمة المضافة');
    expect(el.textContent).toContain('ORB-PRO-128-BLK');
    expect(el.textContent).not.toContain('In stock');
    expect(el.textContent).not.toContain('VAT inclusive');

    localeService.setLocale('en');
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(el.textContent).toContain('Orbit Pro Phone');
    expect(el.textContent).toContain('Nile Tech Store');
    expect(el.textContent).toContain('In stock');
    expect(el.textContent).toContain('VAT inclusive');
  });

  it('updates price, SKU, and stock badge when selecting another variant', async () => {
    const fixture = TestBed.createComponent(ProductDetailComponent);
    fixture.detectChanges();

    flushActivePromotions();
    httpTesting
      .expectOne(`/bff/api/v1/catalog/listings/${LISTING_ID}`)
      .flush(MOCK_PDP_RESPONSE);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const secondVariantBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="variant-btn-44444444-4444-7444-8444-444444444442"]',
    );
    expect(secondVariantBtn).not.toBeNull();
    secondVariantBtn?.click();
    await fixture.whenStable();

    expect(secondVariantBtn?.getAttribute('aria-pressed')).toBe('true');
    expect(el.textContent).toContain('ORB-PRO-256-SLV');
    expect(el.textContent).toContain('غير متوفر حالياً');
    expect(
      el.querySelector('[data-testid="pdp-price"]')?.textContent,
    ).toContain('18');
  });

  it('displays ProblemDetails error alert when listing returns 404 Not Found', async () => {
    const fixture = TestBed.createComponent(ProductDetailComponent);
    fixture.detectChanges();

    flushActivePromotions();
    const req = httpTesting.expectOne(
      `/bff/api/v1/catalog/listings/${LISTING_ID}`,
    );
    req.flush(
      {
        title: 'Listing not found',
        status: 404,
        detail: 'The requested product listing does not exist.',
        traceId: 'trace-pdp-404',
      },
      { status: 404, statusText: 'Not Found' },
    );
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const alert = el.querySelector('[role="alert"]');
    expect(alert).not.toBeNull();
    expect(alert?.textContent).toContain(
      'The requested product listing does not exist.',
    );
    expect(alert?.textContent).toContain('trace-pdp-404');
    expect(el.querySelector('[data-testid="pdp-back-link"]')).not.toBeNull();
  });

  it('fetches active promotions to render promo badge and treats promotion fetch failures as non-fatal', async () => {
    const fixture = TestBed.createComponent(ProductDetailComponent);
    fixture.detectChanges();

    flushActivePromotions([
      {
        promotionId: 'promo-1',
        storeId: MOCK_PDP_RESPONSE.listing.storeId,
        campaignId: null,
        name: 'Flash 15%',
        stage: 'Item',
        stackingGroup: 'Stackable',
        priority: 1,
        totalBudgetMinorUnits: null,
        spentBudgetMinorUnits: 0,
        budgetCurrencyCode: 'EGP',
        allowsCouponStacking: true,
        startsAt: '2026-01-01T00:00:00Z',
        endsAt: '2026-12-31T23:59:59Z',
        isActive: true,
        expiredAt: null,
        createdAt: '2026-01-01T00:00:00Z',
        updatedAt: '2026-01-01T00:00:00Z',
        rule: {
          discountKind: 'Percentage',
          percentage: 15,
          amountMinorUnits: null,
          maxDiscountMinorUnits: null,
          minimumBasketMinorUnits: null,
          buyQuantity: null,
          getQuantity: null,
          currencyCode: 'EGP',
          funding: 'Vendor',
          targetSkuIds: [],
        },
      },
    ]);
    httpTesting
      .expectOne(`/bff/api/v1/catalog/listings/${LISTING_ID}`)
      .flush(MOCK_PDP_RESPONSE);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(
      el.querySelector('orbit-listing-promo-badge')?.textContent,
    ).toContain('15%');

    // Non-fatal failure leaves PDP intact
    const fixture2 = TestBed.createComponent(ProductDetailComponent);
    fixture2.detectChanges();
    const failedPromoReq = httpTesting.expectOne(
      (r) =>
        r.method === 'GET' &&
        r.url === '/bff/api/v1/pricing/promotions' &&
        r.params.get('activeOnly') === 'true',
    );
    failedPromoReq.flush(
      { detail: 'Pricing unavailable' },
      { status: 500, statusText: 'Server Error' },
    );
    httpTesting
      .expectOne(`/bff/api/v1/catalog/listings/${LISTING_ID}`)
      .flush(MOCK_PDP_RESPONSE);
    await fixture2.whenStable();

    expect(fixture2.nativeElement.textContent).toContain('هاتف أوربت برو');
  });

  it('adds selected in-stock variant to CartStore with localized EN/AR feedback and disables button when out of stock', async () => {
    const fixture = TestBed.createComponent(ProductDetailComponent);
    fixture.detectChanges();
    flushActivePromotions();
    httpTesting
      .expectOne(`/bff/api/v1/catalog/listings/${LISTING_ID}`)
      .flush(MOCK_PDP_RESPONSE);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const addBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="pdp-add-to-cart"]',
    );
    expect(addBtn).not.toBeNull();
    expect(addBtn?.disabled).toBe(false);
    expect(addBtn?.textContent).toContain('أضف إلى السلة');

    addBtn?.click();

    const addReq = httpTesting.expectOne('/bff/api/v1/ordering/cart/items');
    expect(addReq.request.method).toBe('POST');
    expect(addReq.request.body).toEqual({
      skuId: MOCK_PDP_RESPONSE.listing.variants[0].variantId,
      storeId: MOCK_PDP_RESPONSE.listing.storeId,
      quantity: 1,
    });
    addReq.flush({
      cartId: 'cart-1',
      isGuest: true,
      status: 'Active',
      expiresAt: null,
      pricedAt: '2026-12-03T12:00:00Z',
      currencyCode: 'EGP',
      subtotalMinorUnits: 1599900,
      items: [],
    });
    await fixture.whenStable();
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="pdp-add-to-cart-success"]')?.textContent,
    ).toContain('تمت الإضافة إلى السلة');

    localeService.setLocale('en');
    await fixture.whenStable();
    expect(addBtn?.textContent).toContain('Add to Cart');
    expect(
      el.querySelector('[data-testid="pdp-add-to-cart-success"]')?.textContent,
    ).toContain('Added to cart');

    // Out-of-stock variant disables Add to Cart
    el.querySelector<HTMLButtonElement>(
      '[data-testid="variant-btn-44444444-4444-7444-8444-444444444442"]',
    )?.click();
    await fixture.whenStable();
    expect(addBtn?.disabled).toBe(true);
  });
});
