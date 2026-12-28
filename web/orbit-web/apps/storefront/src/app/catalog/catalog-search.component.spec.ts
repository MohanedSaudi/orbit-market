import { ChangeDetectionStrategy, Component } from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import {
  GetCategoryTreeResponse,
  PricingService,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { of } from 'rxjs';
import { PlacementBookingDto, SponsoredSlotDto } from '../ads/ads.models';
import { SearchListingsResponse } from './catalog.models';
import { CatalogSearchComponent } from './catalog-search.component';

const CATEGORY_ELECTRONICS_ID = '11111111-1111-7111-8111-111111111111';
const CATEGORY_PHONES_ID = '22222222-2222-7222-8222-222222222222';
const LISTING_1_ID = 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa';
const LISTING_2_ID = 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb';

@Component({
  template: '',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class DummyRouteComponent {}

const MOCK_CATEGORIES: GetCategoryTreeResponse = {
  categories: [
    {
      id: CATEGORY_ELECTRONICS_ID,
      name: { ar: 'إلكترونيات', en: 'Electronics' },
      slug: 'electronics',
      parentId: null,
      isActive: true,
      attributeTemplate: { definitions: [] },
      children: [
        {
          id: CATEGORY_PHONES_ID,
          name: { ar: 'هواتف ذكية', en: 'Smartphones' },
          slug: 'smartphones',
          parentId: CATEGORY_ELECTRONICS_ID,
          isActive: true,
          attributeTemplate: { definitions: [] },
          children: [],
        },
      ],
    },
  ],
};

const PAGE_1_RESPONSE: SearchListingsResponse = {
  items: [
    {
      productId: LISTING_1_ID,
      storeId: '33333333-3333-7333-8333-333333333333',
      storeName: 'Nile Tech Store',
      storeNameAr: 'متجر النيل للتقنية',
      categoryId: CATEGORY_PHONES_ID,
      title: { ar: 'هاتف أوربت برو', en: 'Orbit Pro Phone' },
      slug: 'orbit-pro-phone',
      brand: 'Orbit',
      minPriceMinor: 1599900,
      currency: 'EGP',
      ratingAverage: 4.8,
      ratingCount: 42,
      primaryImageStorageKey: 'products/orbit-pro.webp',
      publishedAt: '2026-11-30T10:00:00Z',
    },
  ],
  nextCursor: 'v1_cursor_page_2',
  hasMore: true,
  appliedSort: 'newest',
};

const PAGE_2_RESPONSE: SearchListingsResponse = {
  items: [
    {
      productId: LISTING_2_ID,
      storeId: '33333333-3333-7333-8333-333333333333',
      storeName: 'Cairo Audio',
      storeNameAr: 'كايرو للصوتيات',
      categoryId: CATEGORY_ELECTRONICS_ID,
      title: { ar: 'سماعة لاسلكية', en: 'Wireless Headphones' },
      slug: 'wireless-headphones',
      brand: 'Orbit',
      minPriceMinor: 249950,
      currency: 'EGP',
      ratingAverage: 4.3,
      ratingCount: 15,
      primaryImageStorageKey: null,
      publishedAt: '2026-11-29T10:00:00Z',
    },
  ],
  nextCursor: null,
  hasMore: false,
  appliedSort: 'newest',
};

describe('CatalogSearchComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;
  let doc: Document;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CatalogSearchComponent],
      providers: [
        provideRouter([
          { path: 'listings/:listingId', component: DummyRouteComponent },
        ]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        { provide: PricingService, useValue: { listPromotions: () => of([]) } },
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

  function flushInitialLoad(
    response: SearchListingsResponse = PAGE_1_RESPONSE,
    sponsoredSlots: readonly SponsoredSlotDto[] = [],
    placements: readonly PlacementBookingDto[] = [],
  ): void {
    const catReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/catalog/categories/tree' &&
        req.params.get('includeInactive') === 'false',
    );
    expect(catReq.request.method).toBe('GET');
    expect(catReq.request.withCredentials).toBe(true);
    catReq.flush(MOCK_CATEGORIES);

    const placementReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/ads/placements' &&
        req.params.get('slotCode') === 'HOMEPAGE_HERO',
    );
    expect(placementReq.request.method).toBe('GET');
    placementReq.flush(placements);

    const sponsoredReq = httpTesting.expectOne(
      (req) => req.url === '/bff/api/v1/ads/sponsored-slots',
    );
    expect(sponsoredReq.request.method).toBe('GET');
    sponsoredReq.flush(sponsoredSlots);

    const listReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/catalog/listings' &&
        req.params.get('pageSize') === '20' &&
        !req.params.has('cursor'),
    );
    expect(listReq.request.method).toBe('GET');
    expect(listReq.request.withCredentials).toBe(true);
    listReq.flush(response);
  }

  it('renders ar-EG RTL listings with VAT-inclusive EGP price and toggles cleanly to en LTR', async () => {
    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad();
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(el.textContent).toContain('هاتف أوربت برو');
    expect(el.textContent).toContain('متجر النيل للتقنية');
    expect(el.textContent).toContain('شامل ضريبة القيمة المضافة');
    expect(el.textContent).not.toContain('Orbit Pro Phone');
    expect(el.textContent).not.toContain('VAT inclusive');

    const pdpLink = el.querySelector<HTMLAnchorElement>(
      `[data-testid="listing-link-${LISTING_1_ID}"]`,
    );
    expect(pdpLink?.getAttribute('href')).toBe(`/listings/${LISTING_1_ID}`);

    localeService.setLocale('en');
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(el.textContent).toContain('Orbit Pro Phone');
    expect(el.textContent).toContain('Nile Tech Store');
    expect(el.textContent).toContain('VAT inclusive');
  });

  it('passes exact faceted search and filter query parameters to GET /bff/api/v1/catalog/listings', async () => {
    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad();
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const setInput = (selector: string, value: string): void => {
      const input = el.querySelector<HTMLInputElement>(selector);
      expect(input).not.toBeNull();
      if (input) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
    };
    const setSelect = (selector: string, value: string): void => {
      const select = el.querySelector<HTMLSelectElement>(selector);
      expect(select).not.toBeNull();
      if (select) {
        select.value = value;
        select.dispatchEvent(new Event('change'));
      }
    };

    setInput('[data-testid="search-query-input"]', 'ايفون');
    setSelect('[data-testid="filter-category"]', CATEGORY_PHONES_ID);
    setInput('[data-testid="filter-brand"]', 'Orbit');
    setInput('[data-testid="filter-min-price"]', '150');
    setInput('[data-testid="filter-max-price"]', '20000');
    setSelect('[data-testid="filter-min-rating"]', '4');
    setSelect('[data-testid="filter-sort"]', 'price_asc');

    const form = el.querySelector<HTMLFormElement>(
      '[data-testid="catalog-search-form"]',
    );
    expect(form).not.toBeNull();
    form?.dispatchEvent(new Event('submit'));

    const sponsoredReq = httpTesting.expectOne(
      (req) => req.url === '/bff/api/v1/ads/sponsored-slots',
    );
    expect(sponsoredReq.request.params.get('q')).toBe('ايفون');
    expect(sponsoredReq.request.params.get('categoryId')).toBe(
      CATEGORY_PHONES_ID,
    );
    sponsoredReq.flush([]);

    const filteredReq = httpTesting.expectOne(
      (req) => req.url === '/bff/api/v1/catalog/listings',
    );
    expect(filteredReq.request.params.get('q')).toBe('ايفون');
    expect(filteredReq.request.params.get('categoryId')).toBe(
      CATEGORY_PHONES_ID,
    );
    expect(filteredReq.request.params.get('brand')).toBe('Orbit');
    expect(filteredReq.request.params.get('minPriceMinor')).toBe('15000');
    expect(filteredReq.request.params.get('maxPriceMinor')).toBe('2000000');
    expect(filteredReq.request.params.get('minRating')).toBe('4');
    expect(filteredReq.request.params.get('sortBy')).toBe('price_asc');
    expect(filteredReq.request.params.get('pageSize')).toBe('20');
    expect(filteredReq.request.params.has('cursor')).toBe(false);

    filteredReq.flush(PAGE_1_RESPONSE);
    await fixture.whenStable();

    const categoryPlacementReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/ads/placements' &&
        req.params.get('slotCode') === 'CATEGORY_TOP',
    );
    categoryPlacementReq.flush([]);
    await fixture.whenStable();
  });

  it('paginates forward and backward using keyset cursors', async () => {
    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad();
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const prevBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="pagination-prev"]',
    );
    const nextBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="pagination-next"]',
    );
    expect(prevBtn?.disabled).toBe(true);
    expect(nextBtn?.disabled).toBe(false);

    nextBtn?.click();

    httpTesting
      .expectOne((req) => req.url === '/bff/api/v1/ads/sponsored-slots')
      .flush([]);

    const page2Req = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/catalog/listings' &&
        req.params.get('cursor') === 'v1_cursor_page_2',
    );
    page2Req.flush(PAGE_2_RESPONSE);
    await fixture.whenStable();

    expect(el.textContent).toContain('سماعة لاسلكية');
    expect(prevBtn?.disabled).toBe(false);
    expect(nextBtn?.disabled).toBe(true);

    prevBtn?.click();

    httpTesting
      .expectOne((req) => req.url === '/bff/api/v1/ads/sponsored-slots')
      .flush([]);

    const page1AgainReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/catalog/listings' && !req.params.has('cursor'),
    );
    page1AgainReq.flush(PAGE_1_RESPONSE);
    await fixture.whenStable();

    expect(el.textContent).toContain('هاتف أوربت برو');
    expect(prevBtn?.disabled).toBe(true);
    expect(nextBtn?.disabled).toBe(false);
  });

  it('displays ProblemDetails validation errors returned by the BFF', async () => {
    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne((req) => req.url === '/bff/api/v1/catalog/categories/tree')
      .flush(MOCK_CATEGORIES);

    httpTesting
      .expectOne(
        (req) =>
          req.url === '/bff/api/v1/ads/placements' &&
          req.params.get('slotCode') === 'HOMEPAGE_HERO',
      )
      .flush([]);

    httpTesting
      .expectOne((req) => req.url === '/bff/api/v1/ads/sponsored-slots')
      .flush([]);

    const failedReq = httpTesting.expectOne(
      (req) => req.url === '/bff/api/v1/catalog/listings',
    );
    failedReq.flush(
      {
        title: 'Invalid search query',
        status: 400,
        detail: 'minPriceMinor cannot exceed maxPriceMinor.',
        traceId: 'trace-cat-400',
        errors: {
          minPriceMinor: ['Minimum price exceeds maximum price.'],
        },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    const alert = (fixture.nativeElement as HTMLElement).querySelector(
      '[role="alert"]',
    );
    expect(alert).not.toBeNull();
    expect(alert?.textContent).toContain(
      'minPriceMinor cannot exceed maxPriceMinor.',
    );
    expect(alert?.textContent).toContain('trace-cat-400');
  });

  it('rejects inverted local price range without sending a BFF request', async () => {
    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad();
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const minInput = el.querySelector<HTMLInputElement>(
      '[data-testid="filter-min-price"]',
    );
    const maxInput = el.querySelector<HTMLInputElement>(
      '[data-testid="filter-max-price"]',
    );
    if (minInput && maxInput) {
      minInput.value = '500';
      minInput.dispatchEvent(new Event('input'));
      maxInput.value = '100';
      maxInput.dispatchEvent(new Event('input'));
    }

    el.querySelector<HTMLFormElement>(
      '[data-testid="catalog-search-form"]',
    )?.dispatchEvent(new Event('submit'));
    await fixture.whenStable();

    httpTesting.expectNone((req) => req.url === '/bff/api/v1/catalog/listings');
    const alert = el.querySelector('[role="alert"]');
    expect(alert).not.toBeNull();
  });

  it('mounts HOMEPAGE_HERO banner on root and switches to CATEGORY_TOP when category filter is active', async () => {
    const heroPlacement: PlacementBookingDto = {
      bookingId: 'b-hero-1',
      slotId: 'slot-hero',
      storeId: '33333333-3333-7333-8333-333333333333',
      startsAt: '2026-01-01T00:00:00Z',
      endsAt: '2099-01-01T00:00:00Z',
      totalFeeMinorUnits: 50000,
      currencyCode: 'EGP',
      creativeUrl: 'https://cdn.orbit.example/banners/hero.webp',
      status: 'Active',
    };
    const categoryPlacement: PlacementBookingDto = {
      ...heroPlacement,
      bookingId: 'b-cat-1',
      slotId: 'slot-cat',
      creativeUrl: 'https://cdn.orbit.example/banners/phones-top.webp',
    };

    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad(PAGE_1_RESPONSE, [], [heroPlacement]);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const heroImg = el.querySelector<HTMLImageElement>(
      '[data-testid="ad-banner-image"]',
    );
    expect(heroImg?.getAttribute('src')).toBe(
      'https://cdn.orbit.example/banners/hero.webp',
    );

    const categorySelect = el.querySelector<HTMLSelectElement>(
      '[data-testid="filter-category"]',
    );
    expect(categorySelect).not.toBeNull();
    if (categorySelect) {
      categorySelect.value = CATEGORY_PHONES_ID;
      categorySelect.dispatchEvent(new Event('change'));
    }
    await fixture.whenStable();

    const catPlacementReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/ads/placements' &&
        req.params.get('slotCode') === 'CATEGORY_TOP',
    );
    catPlacementReq.flush([categoryPlacement]);
    await fixture.whenStable();

    const catImg = el.querySelector<HTMLImageElement>(
      '[data-testid="ad-banner-image"]',
    );
    expect(catImg?.getAttribute('src')).toBe(
      'https://cdn.orbit.example/banners/phones-top.webp',
    );
  });

  it('renders sponsored badge on matching product cards and tracks click via AdsClickTrackerService', async () => {
    const twoItemResponse: SearchListingsResponse = {
      items: [...PAGE_1_RESPONSE.items, ...PAGE_2_RESPONSE.items],
      nextCursor: null,
      hasMore: false,
      appliedSort: 'newest',
    };
    const sponsoredSlots: SponsoredSlotDto[] = [
      {
        campaignId: 'camp-1',
        storeId: '33333333-3333-7333-8333-333333333333',
        productId: LISTING_1_ID,
        slotPosition: 1,
        clickToken: 'tok-sponsored-1',
        tokenExpiresAt: '2099-12-31T23:59:59Z',
      },
    ];

    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad(twoItemResponse, sponsoredSlots, []);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const cards = el.querySelectorAll<HTMLElement>(
      '[data-testid="listing-card"]',
    );
    expect(cards).toHaveLength(2);
    expect(
      cards[0]
        .querySelector('[data-testid="sponsored-badge"]')
        ?.textContent?.trim(),
    ).toBe('إعلان ممول');
    expect(
      cards[1].querySelector('[data-testid="sponsored-badge"]'),
    ).toBeNull();

    // Clicking organic listing does not record an ad click
    cards[1]
      .querySelector<HTMLAnchorElement>(
        `[data-testid="listing-link-${LISTING_2_ID}"]`,
      )
      ?.click();
    httpTesting.expectNone('/bff/api/v1/ads/clicks');

    // Clicking sponsored listing records click token once
    const sponsoredLink = cards[0].querySelector<HTMLAnchorElement>(
      `[data-testid="listing-link-${LISTING_1_ID}"]`,
    );
    sponsoredLink?.click();

    const clickReq = httpTesting.expectOne('/bff/api/v1/ads/clicks');
    expect(clickReq.request.method).toBe('POST');
    expect(clickReq.request.body).toEqual({ clickToken: 'tok-sponsored-1' });
    clickReq.flush({ accepted: true, charged: true });
    await fixture.whenStable();
  });

  it('cancels stale in-flight search request via switchMap when a newer search is submitted', async () => {
    const fixture = TestBed.createComponent(CatalogSearchComponent);
    fixture.detectChanges();
    flushInitialLoad(PAGE_1_RESPONSE, [], []);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const input = el.querySelector<HTMLInputElement>(
      '[data-testid="search-query-input"]',
    );
    const form = el.querySelector<HTMLFormElement>('form');
    if (input && form) {
      input.value = 'first';
      input.dispatchEvent(new Event('input'));
      form.dispatchEvent(new Event('submit'));
    }
    const firstReq = httpTesting.expectOne(
      (r) =>
        r.url === '/bff/api/v1/catalog/listings' &&
        r.params.get('q') === 'first',
    );
    const firstSlots = httpTesting.expectOne(
      (r) =>
        r.url === '/bff/api/v1/ads/sponsored-slots' &&
        r.params.get('q') === 'first',
    );

    if (input && form) {
      input.value = 'second';
      input.dispatchEvent(new Event('input'));
      form.dispatchEvent(new Event('submit'));
    }
    expect(firstReq.cancelled).toBe(true);
    expect(firstSlots.cancelled).toBe(true);

    httpTesting
      .expectOne(
        (r) =>
          r.url === '/bff/api/v1/catalog/listings' &&
          r.params.get('q') === 'second',
      )
      .flush(PAGE_2_RESPONSE);
    httpTesting
      .expectOne(
        (r) =>
          r.url === '/bff/api/v1/ads/sponsored-slots' &&
          r.params.get('q') === 'second',
      )
      .flush([]);
    await fixture.whenStable();
  });
});
