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
  CancelOrderResponse,
  GetOrderTimelineResponse,
  ListBuyerOrdersResponse,
  TrackShipmentResponse,
} from './orders.models';
import { OrdersPageComponent } from './orders-page.component';

const CONFIRMED_ID = '11111111-1111-7111-8111-111111111111';
const SHIPPED_ID = '22222222-2222-7222-8222-222222222222';
const SHIPMENT_ID = '33333333-3333-7333-8333-333333333333';

const BUYER_ORDERS: ListBuyerOrdersResponse = {
  buyerId: 'buyer-1',
  orders: [
    {
      subOrderId: CONFIRMED_ID,
      orderGroupId: 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa',
      storeId: 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb',
      status: 'Confirmed',
      subtotalMinorUnits: 120000,
      shippingFeeMinorUnits: 5000,
      totalMinorUnits: 125000,
      currencyCode: 'EGP',
      activeLineCount: 2,
      totalItemQuantity: 3,
      placedAt: '2026-12-01T10:00:00Z',
      confirmedAt: '2026-12-01T10:05:00Z',
      packedAt: null,
      shippedAt: null,
      deliveredAt: null,
      cancelledAt: null,
    },
    {
      subOrderId: SHIPPED_ID,
      orderGroupId: 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa',
      storeId: 'cccccccc-cccc-7ccc-8ccc-cccccccccccc',
      status: 'Shipped',
      subtotalMinorUnits: 85000,
      shippingFeeMinorUnits: 4000,
      totalMinorUnits: 89000,
      currencyCode: 'EGP',
      activeLineCount: 1,
      totalItemQuantity: 1,
      placedAt: '2026-11-30T09:00:00Z',
      confirmedAt: '2026-11-30T09:05:00Z',
      packedAt: '2026-11-30T11:00:00Z',
      shippedAt: '2026-11-30T14:00:00Z',
      deliveredAt: null,
      cancelledAt: null,
    },
  ],
};

const CONFIRMED_TIMELINE: GetOrderTimelineResponse = {
  subOrderId: CONFIRMED_ID,
  orderGroupId: 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa',
  buyerId: 'buyer-1',
  storeId: 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb',
  currentStatus: 'Confirmed',
  returnWindowClosesAt: null,
  entries: [
    { milestone: 'Placed', occurredAt: '2026-12-01T10:00:00Z', details: null },
    {
      milestone: 'Confirmed',
      occurredAt: '2026-12-01T10:05:00Z',
      details: null,
    },
  ],
};

const SHIPPED_TIMELINE: GetOrderTimelineResponse = {
  subOrderId: SHIPPED_ID,
  orderGroupId: 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa',
  buyerId: 'buyer-1',
  storeId: 'cccccccc-cccc-7ccc-8ccc-cccccccccccc',
  currentStatus: 'Shipped',
  returnWindowClosesAt: null,
  entries: [
    { milestone: 'Placed', occurredAt: '2026-11-30T09:00:00Z', details: null },
    {
      milestone: 'Confirmed',
      occurredAt: '2026-11-30T09:05:00Z',
      details: null,
    },
    { milestone: 'Packed', occurredAt: '2026-11-30T11:00:00Z', details: null },
    {
      milestone: 'Shipped',
      occurredAt: '2026-11-30T14:00:00Z',
      details: `ShipmentId:${SHIPMENT_ID}`,
    },
  ],
};

const SHIPMENT_TRACKING: TrackShipmentResponse = {
  shipmentId: SHIPMENT_ID,
  subOrderId: SHIPPED_ID,
  storeId: 'cccccccc-cccc-7ccc-8ccc-cccccccccccc',
  direction: 'Outbound',
  status: 'InTransit',
  carrierCode: 'BOSTA',
  trackingNumber: 'BOSTA-EG-991122',
  createdAt: '2026-11-30T13:55:00Z',
  updatedAt: '2026-12-01T08:00:00Z',
  deliveredAt: null,
  failedAt: null,
  events: [
    {
      externalEventId: 'evt-1',
      reportedStatus: 'InTransit',
      location: 'Cairo Hub',
      description: 'Out for hub transfer',
      occurredAt: '2026-12-01T08:00:00Z',
      recordedAt: '2026-12-01T08:01:00Z',
    },
  ],
};

describe('OrdersPageComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [OrdersPageComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
      ],
    }).compileComponents();

    TestBed.inject(AuthStore).setAuthenticated({
      sub: 'buyer-1',
      email: 'buyer@orbit.eg',
      name: 'Salma Tarek',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-01T09:50:00Z',
      roles: ['Buyer'],
    });
    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
    localeService.setLocale('en');
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('loads buyer orders, displays timeline for Confirmed order, and cancels via BFF', () => {
    const fixture = TestBed.createComponent(OrdersPageComponent);
    fixture.detectChanges();

    const listReq = httpTesting.expectOne(
      '/bff/api/v1/ordering/orders?limit=50',
    );
    expect(listReq.request.method).toBe('GET');
    expect(listReq.request.headers.get('X-CSRF')).toBe('1');
    listReq.flush(BUYER_ORDERS);

    const timelineReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/orders/${CONFIRMED_ID}/timeline`,
    );
    timelineReq.flush(CONFIRMED_TIMELINE);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('[data-testid="order-card"]').length).toBe(2);
    expect(
      el.querySelector('[data-testid="cancel-order-form"]'),
    ).not.toBeNull();
    expect(el.querySelector('[data-testid="return-guidance"]')).toBeNull();

    const reasonInput = el.querySelector(
      '[data-testid="cancel-reason-input"]',
    ) as HTMLInputElement;
    reasonInput.value = 'Ordered wrong size';
    reasonInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const cancelBtn = el.querySelector(
      '[data-testid="cancel-order-btn"]',
    ) as HTMLButtonElement;
    cancelBtn.click();

    const cancelReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/orders/${CONFIRMED_ID}/cancel`,
    );
    expect(cancelReq.request.method).toBe('POST');
    expect(cancelReq.request.body).toEqual({ reason: 'Ordered wrong size' });

    const cancelResponse: CancelOrderResponse = {
      subOrderId: CONFIRMED_ID,
      orderGroupId: 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa',
      storeId: 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb',
      status: 'Cancelled',
      refundableMinorUnits: 125000,
      currencyCode: 'EGP',
      reason: 'Ordered wrong size',
      cancelledAt: '2026-12-01T10:15:00Z',
    };
    cancelReq.flush(cancelResponse);

    const refreshedTimelineReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/orders/${CONFIRMED_ID}/timeline`,
    );
    refreshedTimelineReq.flush({
      ...CONFIRMED_TIMELINE,
      currentStatus: 'Cancelled',
      entries: [
        ...CONFIRMED_TIMELINE.entries,
        {
          milestone: 'Cancelled',
          occurredAt: '2026-12-01T10:15:00Z',
          details: 'Ordered wrong size',
        },
      ],
    });
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="cancel-success"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="cancel-order-form"]')).toBeNull();
  });

  it('hides Cancel button, shows return guidance, and loads shipment tracking for Shipped order', () => {
    const fixture = TestBed.createComponent(OrdersPageComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/ordering/orders?limit=50')
      .flush(BUYER_ORDERS);
    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${CONFIRMED_ID}/timeline`)
      .flush(CONFIRMED_TIMELINE);
    fixture.detectChanges();

    const cards = (fixture.nativeElement as HTMLElement).querySelectorAll(
      '[data-testid="order-card"]',
    );
    (cards[1] as HTMLButtonElement).click();

    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${SHIPPED_ID}/timeline`)
      .flush(SHIPPED_TIMELINE);
    httpTesting
      .expectOne(`/bff/api/v1/fulfillment/shipments/${SHIPMENT_ID}/tracking`)
      .flush(SHIPMENT_TRACKING);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="cancel-order-form"]')).toBeNull();
    expect(el.querySelector('[data-testid="return-guidance"]')).not.toBeNull();
    expect(el.textContent).toContain('BOSTA-EG-991122');
    expect(el.textContent).toContain('Cairo Hub');
  });

  it('handles 409 CannotCancelAfterShipment ProblemDetails and switches between ar-EG RTL and en LTR', () => {
    const fixture = TestBed.createComponent(OrdersPageComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/ordering/orders?limit=50')
      .flush(BUYER_ORDERS);
    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${CONFIRMED_ID}/timeline`)
      .flush(CONFIRMED_TIMELINE);
    fixture.detectChanges();

    const component = fixture.componentInstance;
    component.cancelReason.set('Too late');
    component.submitCancel();

    httpTesting
      .expectOne(`/bff/api/v1/ordering/orders/${CONFIRMED_ID}/cancel`)
      .flush(
        {
          title: 'Cannot cancel after shipment',
          status: 409,
          detail: 'Order has already shipped. Please use the return flow.',
          code: 'SubOrder.CannotCancelAfterShipment',
          returnFlowUrl: `/api/v1/ordering/orders/${CONFIRMED_ID}/returns`,
        },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(
      el.querySelector('[data-testid="cancel-error"]')?.textContent,
    ).toContain('Order has already shipped');
    expect(el.querySelector('[data-testid="return-guidance"]')).not.toBeNull();

    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    const pageSection = el.querySelector('.orders-page') as HTMLElement;
    expect(pageSection.getAttribute('dir')).toBe('rtl');
    expect(el.textContent).toContain('طلباتي');
  });
});
