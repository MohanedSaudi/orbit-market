import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import {
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService, provideOrbitLocale } from '@orbit-web/shared/i18n';
import { ProductReviewsPageComponent } from './product-reviews-page.component';
import {
  ListProductReviewsResponse,
  RatingSummaryResponse,
} from './reviews.models';

const PRODUCT_ID = '11111111-1111-7111-8111-111111111111';
const ORDER_LINE_ID = '22222222-2222-7222-8222-222222222222';

const SUMMARY: RatingSummaryResponse = {
  productId: PRODUCT_ID,
  averageRating: 4.5,
  reviewCount: 2,
  oneStarCount: 0,
  twoStarCount: 0,
  threeStarCount: 0,
  fourStarCount: 1,
  fiveStarCount: 1,
};

const REVIEWS: ListProductReviewsResponse = {
  productId: PRODUCT_ID,
  page: 1,
  pageSize: 20,
  totalCount: 2,
  items: [
    {
      reviewId: 'rev-1',
      productId: PRODUCT_ID,
      authorDisplayName: 'Mona',
      isAnonymized: false,
      rating: 5,
      title: 'Great',
      body: 'Fast delivery and solid quality.',
      createdAtUtc: '2026-12-10T10:00:00Z',
    },
  ],
};

describe('ProductReviewsPageComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ProductReviewsPageComponent],
      providers: [
        provideOrbitLocale('en'),
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth({}),
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  function flushInitialLoad(): void {
    httpTesting
      .expectOne(`/bff/api/v1/reviews/products/${PRODUCT_ID}/rating-summary`)
      .flush(SUMMARY);
    httpTesting
      .expectOne(
        `/bff/api/v1/reviews/products/${PRODUCT_ID}?page=1&pageSize=20`,
      )
      .flush(REVIEWS);
  }

  it('loads and renders rating summary and approved reviews', () => {
    const fixture = TestBed.createComponent(ProductReviewsPageComponent);
    fixture.componentRef.setInput('productId', PRODUCT_ID);
    fixture.detectChanges();

    flushInitialLoad();
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('4.5');
    expect(text).toContain('Mona');
    expect(text).toContain('Fast delivery and solid quality.');
  });

  it('validates required fields and submits a verified review', () => {
    const fixture = TestBed.createComponent(ProductReviewsPageComponent);
    fixture.componentRef.setInput('productId', PRODUCT_ID);
    fixture.detectChanges();
    flushInitialLoad();

    const comp = fixture.componentInstance;
    comp.submitReview();
    fixture.detectChanges();
    expect(comp.formError()).toContain('order line ID');

    comp.orderLineIdInput.set(ORDER_LINE_ID);
    comp.rating.set(5);
    comp.titleInput.set('Excellent');
    comp.bodyInput.set('Matches the description.');
    comp.submitReview();

    const req = httpTesting.expectOne('/bff/api/v1/reviews');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({
      orderLineId: ORDER_LINE_ID,
      rating: 5,
      title: 'Excellent',
      body: 'Matches the description.',
      authorDisplayName: null,
    });
    req.flush(
      {
        reviewId: 'rev-2',
        orderLineId: ORDER_LINE_ID,
        productId: PRODUCT_ID,
        status: 'Pending',
        createdAtUtc: '2026-12-20T09:00:00Z',
      },
      { status: 201, statusText: 'Created' },
    );

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('awaiting moderation');
  });

  it('shows ProblemDetails error on 422 verified purchase failure', () => {
    const fixture = TestBed.createComponent(ProductReviewsPageComponent);
    fixture.componentRef.setInput('productId', PRODUCT_ID);
    fixture.componentRef.setInput('orderLineId', ORDER_LINE_ID);
    fixture.detectChanges();
    flushInitialLoad();

    const comp = fixture.componentInstance;
    comp.bodyInput.set('Too early');
    comp.submitReview();

    httpTesting.expectOne('/bff/api/v1/reviews').flush(
      {
        title: 'Validation Error',
        status: 422,
        detail: 'Reviews can only be submitted for delivered order lines.',
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain(
      'Reviews can only be submitted for delivered order lines.',
    );
  });

  it('switches direction to rtl and renders Arabic copy', () => {
    localeService.setLocale('ar-EG');
    const fixture = TestBed.createComponent(ProductReviewsPageComponent);
    fixture.componentRef.setInput('productId', PRODUCT_ID);
    fixture.detectChanges();
    flushInitialLoad();
    fixture.detectChanges();

    const section = fixture.nativeElement.querySelector(
      'section',
    ) as HTMLElement;
    expect(section.getAttribute('dir')).toBe('rtl');
    expect(section.textContent).toContain('تقييمات العملاء');
  });
});
