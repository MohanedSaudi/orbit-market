import { DOCUMENT } from '@angular/core';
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
import {
  ListVendorProductsResponse,
  VendorApplicationDto,
} from '@orbit-web/shared/data-access';
import { LocaleService, provideOrbitLocale } from '@orbit-web/shared/i18n';
import { AdminModerationQueueComponent } from './admin-moderation-queue.component';

const PENDING_VENDOR: VendorApplicationDto = {
  id: 'app-1',
  applicantUserId: 'user-101',
  businessName: 'Delta Electronics',
  businessNameAr: 'إلكترونيات الدلتا',
  status: 'Pending',
  documents: [
    {
      documentType: 'CommercialRegistration',
      fileName: 'cr.pdf',
      storageKey: 'onboarding/CommercialRegistration/cr.pdf',
      contentType: 'application/pdf',
      uploadedAt: '2026-12-01T09:00:00Z',
    },
  ],
  submittedAt: '2026-12-01T09:05:00Z',
  reviewedAt: null,
  reviewedByUserId: null,
  rejectionReason: null,
  approvedStoreId: null,
};

const SUBMITTED_PRODUCTS: ListVendorProductsResponse = {
  items: [
    {
      productId: 'prod-1',
      storeId: 'store-1',
      categoryId: 'cat-1',
      title: { ar: 'سماعة لاسلكية', en: 'Wireless Headphones' },
      slug: 'wireless-headphones',
      brand: 'Orbit Audio',
      status: 'Submitted',
      variantCount: 3,
      createdAt: '2026-12-01T10:00:00Z',
      updatedAt: '2026-12-01T10:05:00Z',
    },
  ],
  nextCursorCreatedAt: null,
  nextCursorId: null,
  hasMore: false,
};

describe('AdminModerationQueueComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AdminModerationQueueComponent],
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

  it('loads pending vendor applications, approves one, and refreshes the queue', async () => {
    const fixture = TestBed.createComponent(AdminModerationQueueComponent);
    fixture.detectChanges();

    const initialReq = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/pending',
    );
    expect(initialReq.request.method).toBe('GET');
    expect(initialReq.request.headers.get('X-CSRF')).toBe('1');
    initialReq.flush([PENDING_VENDOR]);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Delta Electronics');

    const approveBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="approve-vendor-app-1"]',
    );
    approveBtn?.click();
    fixture.detectChanges();

    const approveReq = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/app-1/approve',
    );
    expect(approveReq.request.method).toBe('POST');
    approveReq.flush({ storeId: 'store-777' });

    const refreshReq = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/pending',
    );
    refreshReq.flush([]);
    await fixture.whenStable();

    expect(el.textContent).toContain('store-777');
    expect(el.textContent).toContain('No pending vendor applications.');
  });

  it('requires a reason when rejecting a vendor application and refreshes after rejection', async () => {
    const fixture = TestBed.createComponent(AdminModerationQueueComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/vendors/applications/pending')
      .flush([PENDING_VENDOR]);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const rejectBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="reject-vendor-app-1"]',
    );
    rejectBtn?.click();
    fixture.detectChanges();

    httpTesting.expectNone('/bff/api/v1/vendors/applications/app-1/reject');
    expect(
      el.querySelector('[data-testid="vendor-reject-error-app-1"]')
        ?.textContent,
    ).toContain('A rejection reason is required');

    const reasonInput = el.querySelector<HTMLInputElement>(
      '[data-testid="vendor-reject-reason-app-1"]',
    );
    if (reasonInput) {
      reasonInput.value = 'Commercial registration is unreadable.';
      reasonInput.dispatchEvent(new Event('input'));
    }
    fixture.detectChanges();

    rejectBtn?.click();
    fixture.detectChanges();

    const rejectReq = httpTesting.expectOne(
      '/bff/api/v1/vendors/applications/app-1/reject',
    );
    expect(rejectReq.request.method).toBe('POST');
    expect(rejectReq.request.body).toEqual({
      reason: 'Commercial registration is unreadable.',
    });
    rejectReq.flush(null, { status: 204, statusText: 'No Content' });

    httpTesting.expectOne('/bff/api/v1/vendors/applications/pending').flush([]);
    await fixture.whenStable();

    expect(el.textContent).toContain('Application rejected.');
  });

  it('loads submitted products for a store and supports approve and reject-with-reason flows', async () => {
    const fixture = TestBed.createComponent(AdminModerationQueueComponent);
    fixture.detectChanges();

    httpTesting.expectOne('/bff/api/v1/vendors/applications/pending').flush([]);
    await fixture.whenStable();

    const el = fixture.nativeElement as HTMLElement;
    const storeInput = el.querySelector<HTMLInputElement>(
      '[data-testid="store-id-input"]',
    );
    if (storeInput) {
      storeInput.value = 'store-1';
      storeInput.dispatchEvent(new Event('input'));
    }

    const loadForm = el.querySelector<HTMLFormElement>(
      '[data-testid="load-products-form"]',
    );
    loadForm?.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    const listReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/catalog/stores/store-1/products' &&
        req.params.get('status') === 'Submitted',
    );
    listReq.flush(SUBMITTED_PRODUCTS);
    await fixture.whenStable();

    expect(el.textContent).toContain('Wireless Headphones');

    // Attempt reject without reason -> blocked inline
    const rejectBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="reject-product-prod-1"]',
    );
    rejectBtn?.click();
    fixture.detectChanges();

    httpTesting.expectNone('/bff/api/v1/catalog/products/prod-1/reject');
    expect(
      el.querySelector('[data-testid="product-reject-error-prod-1"]')
        ?.textContent,
    ).toContain('A rejection reason is required');

    // Approve product -> refreshes submitted products list
    const approveBtn = el.querySelector<HTMLButtonElement>(
      '[data-testid="approve-product-prod-1"]',
    );
    approveBtn?.click();
    fixture.detectChanges();

    const approveReq = httpTesting.expectOne(
      '/bff/api/v1/catalog/products/prod-1/approve',
    );
    expect(approveReq.request.method).toBe('POST');
    approveReq.flush(null, { status: 204, statusText: 'No Content' });

    const refreshProductsReq = httpTesting.expectOne(
      (req) =>
        req.url === '/bff/api/v1/catalog/stores/store-1/products' &&
        req.params.get('status') === 'Submitted',
    );
    refreshProductsReq.flush({
      items: [],
      nextCursorCreatedAt: null,
      nextCursorId: null,
      hasMore: false,
    });
    await fixture.whenStable();

    expect(el.textContent).toContain('Product approved and published.');

    // Verify RTL logical token compatibility when toggled to ar-EG
    const doc = TestBed.inject(DOCUMENT);
    localeService.setLocale('ar-EG');
    await fixture.whenStable();
    expect(doc.documentElement.dir).toBe('rtl');
    expect(el.textContent).toContain('قوائم المراجعة والاعتماد');
  });
});
