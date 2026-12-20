import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService, provideOrbitLocale } from '@orbit-web/shared/i18n';
import { ReviewModerationQueueComponent } from './review-moderation-queue.component';
import { PendingReviewItem } from './review-moderation.models';

const REVIEW: PendingReviewItem = {
  reviewId: 'rev-10',
  productId: 'prod-1',
  authorDisplayName: 'Omar',
  rating: 4,
  title: 'Good value',
  body: 'Works as expected.',
  createdAtUtc: '2026-12-19T12:00:00Z',
};

describe('ReviewModerationQueueComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ReviewModerationQueueComponent],
      providers: [
        provideOrbitLocale('en'),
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

  it('approves a pending review and posts approve: true', () => {
    const fixture = TestBed.createComponent(ReviewModerationQueueComponent);
    fixture.componentRef.setInput('reviews', [REVIEW]);
    fixture.detectChanges();

    fixture.componentInstance.approve(REVIEW.reviewId);
    const req = httpTesting.expectOne('/bff/api/v1/reviews/rev-10/moderate');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ approve: true, reason: null });
    req.flush({
      reviewId: REVIEW.reviewId,
      status: 'Approved',
      moderatedAtUtc: '2026-12-20T09:00:00Z',
    });

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Review approved.');
  });

  it('requires a reason before rejecting and posts reason when provided', () => {
    const fixture = TestBed.createComponent(ReviewModerationQueueComponent);
    fixture.componentRef.setInput('reviews', [REVIEW]);
    fixture.detectChanges();

    const comp = fixture.componentInstance;
    comp.reject(REVIEW.reviewId);
    fixture.detectChanges();
    expect(comp.errorMessage()).toContain('Rejection reason is required.');

    comp.setReason(REVIEW.reviewId, 'Contains spam link');
    comp.reject(REVIEW.reviewId);
    const req = httpTesting.expectOne('/bff/api/v1/reviews/rev-10/moderate');
    expect(req.request.body).toEqual({
      approve: false,
      reason: 'Contains spam link',
    });
    req.flush({
      reviewId: REVIEW.reviewId,
      status: 'Rejected',
      moderatedAtUtc: '2026-12-20T09:05:00Z',
    });

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Review rejected.');
  });

  it('displays ProblemDetails detail on API failure', () => {
    const fixture = TestBed.createComponent(ReviewModerationQueueComponent);
    fixture.componentRef.setInput('reviews', [REVIEW]);
    fixture.detectChanges();

    fixture.componentInstance.approve(REVIEW.reviewId);
    httpTesting
      .expectOne('/bff/api/v1/reviews/rev-10/moderate')
      .flush(
        { status: 409, detail: 'Only pending reviews can be moderated.' },
        { status: 409, statusText: 'Conflict' },
      );

    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain(
      'Only pending reviews can be moderated.',
    );
  });

  it('renders RTL layout and Arabic copy when locale is ar-EG', () => {
    localeService.setLocale('ar-EG');
    const fixture = TestBed.createComponent(ReviewModerationQueueComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/reviews/pending?page=1&pageSize=20')
      .flush({ page: 1, pageSize: 20, totalCount: 0, items: [] });
    fixture.detectChanges();

    const section = fixture.nativeElement.querySelector(
      'section',
    ) as HTMLElement;
    expect(section.getAttribute('dir')).toBe('rtl');
    expect(section.textContent).toContain('قائمة مراجعة التقييمات');
  });

  it('loads pending reviews from GET /api/v1/reviews/pending on init', () => {
    const fixture = TestBed.createComponent(ReviewModerationQueueComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/reviews/pending?page=1&pageSize=20')
      .flush({ page: 1, pageSize: 20, totalCount: 1, items: [REVIEW] });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Omar');
    expect(fixture.nativeElement.textContent).toContain('Good value');
  });
});
