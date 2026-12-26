import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthStore, csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  GetOrderTimelineResponse,
  ListBuyerOrdersResponse,
} from '../orders/orders.models';
import { ReturnRequestResponse } from './returns.models';
import { ReturnRequestPageComponent } from './return-request-page.component';

const OPEN_SUB_ORDER_ID = '11111111-1111-7111-8111-111111111111';
const CLOSED_SUB_ORDER_ID = '22222222-2222-7222-8222-222222222222';
const RETURN_ID = '33333333-3333-7333-8333-333333333333';
const ORDER_GROUP_ID = 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa';
const STORE_ID = 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb';

const FUTURE_DEADLINE = '2099-12-31T23:59:59Z';
const PAST_DEADLINE = '2020-01-15T12:00:00Z';

const BUYER_ORDERS: ListBuyerOrdersResponse = {
  buyerId: 'buyer-1',
  orders: [
    {
      subOrderId: OPEN_SUB_ORDER_ID,
      orderGroupId: ORDER_GROUP_ID,
      storeId: STORE_ID,
      status: 'Delivered',
      subtotalMinorUnits: 95000,
      shippingFeeMinorUnits: 5000,
      totalMinorUnits: 100000,
      currencyCode: 'EGP',
      activeLineCount: 1,
      totalItemQuantity: 1,
      placedAt: '2026-12-01T10:00:00Z',
      confirmedAt: '2026-12-01T10:05:00Z',
      packedAt: '2026-12-01T12:00:00Z',
      shippedAt: '2026-12-01T15:00:00Z',
      deliveredAt: '2026-12-05T10:00:00Z',
      cancelledAt: null,
    },
    {
      subOrderId: CLOSED_SUB_ORDER_ID,
      orderGroupId: ORDER_GROUP_ID,
      storeId: STORE_ID,
      status: 'Completed',
      subtotalMinorUnits: 60000,
      shippingFeeMinorUnits: 4000,
      totalMinorUnits: 64000,
      currencyCode: 'EGP',
      activeLineCount: 1,
      totalItemQuantity: 1,
      placedAt: '2020-01-01T10:00:00Z',
      confirmedAt: '2020-01-01T10:05:00Z',
      packedAt: '2020-01-01T11:00:00Z',
      shippedAt: '2020-01-01T13:00:00Z',
      deliveredAt: '2020-01-01T18:00:00Z',
      cancelledAt: null,
    },
  ],
};

const OPEN_TIMELINE: GetOrderTimelineResponse = {
  subOrderId: OPEN_SUB_ORDER_ID,
  orderGroupId: ORDER_GROUP_ID,
  buyerId: 'buyer-1',
  storeId: STORE_ID,
  currentStatus: 'Delivered',
  returnWindowClosesAt: FUTURE_DEADLINE,
  entries: [
    {
      milestone: 'Delivered',
      occurredAt: '2026-12-05T10:00:00Z',
      details: null,
    },
  ],
};

const CLOSED_TIMELINE: GetOrderTimelineResponse = {
  subOrderId: CLOSED_SUB_ORDER_ID,
  orderGroupId: ORDER_GROUP_ID,
  buyerId: 'buyer-1',
  storeId: STORE_ID,
  currentStatus: 'Completed',
  returnWindowClosesAt: PAST_DEADLINE,
  entries: [
    {
      milestone: 'Completed',
      occurredAt: PAST_DEADLINE,
      details: null,
    },
  ],
};

describe('ReturnRequestPageComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ReturnRequestPageComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
      ],
    }).compileComponents();

    TestBed.inject(AuthStore).setAuthenticated({
      sub: 'buyer-1',
      email: 'buyer@orbit.eg',
      name: 'Nour Hassan',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-05T10:00:00Z',
      roles: ['Buyer'],
    });
    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
    localeService.setLocale('en');
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('submits return request with reason, details, and validated photos for delivered order within window', () => {
    const fixture = TestBed.createComponent(ReturnRequestPageComponent);
    fixture.detectChanges();

    const listReq = httpTesting.expectOne(
      '/bff/api/v1/ordering/orders?limit=50',
    );
    expect(listReq.request.headers.get('X-CSRF')).toBe('1');
    listReq.flush(BUYER_ORDERS);

    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${OPEN_SUB_ORDER_ID}/timeline`)
      .flush(OPEN_TIMELINE);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="window-closed-banner"]')).toBeNull();
    expect(el.querySelector('[data-testid="return-form"]')).not.toBeNull();

    // Reject unsafe photo URL first
    const photoInput = el.querySelector(
      '[data-testid="photo-url-input"]',
    ) as HTMLInputElement;
    const addPhotoBtn = el.querySelector(
      '[data-testid="add-photo-btn"]',
    ) as HTMLButtonElement;
    photoInput.value = 'javascript:alert(1)';
    photoInput.dispatchEvent(new Event('input'));
    addPhotoBtn.click();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="photo-error"]')).not.toBeNull();

    // Add valid HTTPS photo URL
    photoInput.value = 'https://cdn.orbit.eg/returns/box-damage.jpg';
    photoInput.dispatchEvent(new Event('input'));
    addPhotoBtn.click();
    fixture.detectChanges();
    expect(el.querySelectorAll('[data-testid="photo-item"]').length).toBe(1);

    // Choose reason + details and submit
    const reasonSelect = el.querySelector(
      '[data-testid="return-reason-select"]',
    ) as HTMLSelectElement;
    reasonSelect.value = 'DamagedInTransit';
    reasonSelect.dispatchEvent(new Event('change'));

    const detailsInput = el.querySelector(
      '[data-testid="return-details-input"]',
    ) as HTMLTextAreaElement;
    detailsInput.value = 'Corner crushed upon arrival';
    detailsInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const submitBtn = el.querySelector(
      '[data-testid="submit-return-btn"]',
    ) as HTMLButtonElement;
    submitBtn.click();

    const postReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/orders/${OPEN_SUB_ORDER_ID}/returns`,
    );
    expect(postReq.request.method).toBe('POST');
    expect(postReq.request.headers.get('X-CSRF')).toBe('1');
    expect(postReq.request.body).toEqual({
      reason: 'DamagedInTransit',
      details: 'Corner crushed upon arrival',
      photoUrls: ['https://cdn.orbit.eg/returns/box-damage.jpg'],
    });

    const created: ReturnRequestResponse = {
      returnRequestId: RETURN_ID,
      subOrderId: OPEN_SUB_ORDER_ID,
      orderGroupId: ORDER_GROUP_ID,
      buyerId: 'buyer-1',
      storeId: STORE_ID,
      status: 'Requested',
      reason: 'DamagedInTransit',
      details: 'Corner crushed upon arrival',
      photoUrls: ['https://cdn.orbit.eg/returns/box-damage.jpg'],
      maxRefundableMinorUnits: 100000,
      refundMinorUnits: null,
      currencyCode: 'EGP',
      requestedAt: '2026-12-06T10:00:00Z',
      approvedAt: null,
      rejectedAt: null,
      rejectionReason: null,
      completedAt: null,
      resolutionNote: null,
    };
    postReq.flush(created, { status: 201, statusText: 'Created' });
    fixture.detectChanges();

    const submitted = el.querySelector('[data-testid="return-submitted"]');
    expect(submitted).not.toBeNull();
    expect(submitted?.textContent).toContain(RETURN_ID);
  });

  it('shows clear deadline message when return window is closed in timeline or 409 Return.ReturnWindowClosed, and supports AR-EG RTL', () => {
    const fixture = TestBed.createComponent(ReturnRequestPageComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/ordering/orders?limit=50')
      .flush(BUYER_ORDERS);
    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${OPEN_SUB_ORDER_ID}/timeline`)
      .flush(OPEN_TIMELINE);
    fixture.detectChanges();

    // Server-side 409 Return.ReturnWindowClosed with deadline extensions
    const component = fixture.componentInstance;
    component.submitReturn();

    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${OPEN_SUB_ORDER_ID}/returns`)
      .flush(
        {
          title: 'Return window closed',
          status: 409,
          code: 'Return.ReturnWindowClosed',
          detail:
            'The 14-day return window for this sub-order closed on 2026-11-20T12:00:00Z.',
          returnWindowDays: 14,
          returnWindowClosesAt: '2026-11-20T12:00:00Z',
        },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const closedBanner = el.querySelector(
      '[data-testid="window-closed-banner"]',
    );
    expect(closedBanner).not.toBeNull();
    expect(closedBanner?.textContent).toContain('14');
    expect(closedBanner?.textContent).toContain('2026');

    // Select proactively closed order (Completed / past deadline)
    const orderBtns = el.querySelectorAll('[data-testid="return-order-card"]');
    (orderBtns[1] as HTMLButtonElement).click();

    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${CLOSED_SUB_ORDER_ID}/timeline`)
      .flush(CLOSED_TIMELINE);
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="window-closed-banner"]'),
    ).not.toBeNull();
    expect(el.querySelector('[data-testid="return-form"]')).toBeNull();

    // Switch to Arabic RTL
    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    const section = el.querySelector('.returns-page') as HTMLElement;
    expect(section.getAttribute('dir')).toBe('rtl');
    expect(section.textContent).toContain('طلب استرجاع');
    expect(
      el.querySelector('[data-testid="window-closed-banner"]')?.textContent,
    ).toContain('أُغلقت نافذة الاسترجاع');
  });
});
