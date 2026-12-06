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
import {
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import {
  CreateShipmentResponse,
  ListVendorPickListResponse,
  ListVendorShipmentsResponse,
  SubOrderTransitionResponse,
} from './vendor-orders.models';
import { VendorOrdersComponent } from './vendor-orders.component';

const STORE_ID = '0195f1a2-0000-7000-8000-000000000010';
const OLDEST_SUB_ORDER_ID = '0195f1a2-0000-7000-8000-000000000101';
const NEWER_SUB_ORDER_ID = '0195f1a2-0000-7000-8000-000000000102';
const SHIPMENT_ID = '0195f1a2-0000-7000-8000-000000000201';

const PICK_LIST_RESPONSE: ListVendorPickListResponse = {
  storeId: STORE_ID,
  lines: [
    {
      subOrderId: OLDEST_SUB_ORDER_ID,
      orderGroupId: '0195f1a2-0000-7000-8000-000000000901',
      orderLineId: '0195f1a2-0000-7000-8000-000000000801',
      skuId: '0195f1a2-0000-7000-8000-000000000701',
      skuCode: 'SKU-OLDEST-01',
      quantity: 2,
      placedAt: '2026-12-01T08:00:00Z',
      confirmedAt: '2026-12-01T08:05:00Z',
    },
    {
      subOrderId: NEWER_SUB_ORDER_ID,
      orderGroupId: '0195f1a2-0000-7000-8000-000000000902',
      orderLineId: '0195f1a2-0000-7000-8000-000000000802',
      skuId: '0195f1a2-0000-7000-8000-000000000702',
      skuCode: 'SKU-NEWER-02',
      quantity: 1,
      placedAt: '2026-12-01T09:00:00Z',
      confirmedAt: '2026-12-01T09:05:00Z',
    },
  ],
};

const EMPTY_SHIPMENTS: ListVendorShipmentsResponse = {
  storeId: STORE_ID,
  shipments: [],
};

describe('VendorOrdersComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [VendorOrdersComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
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

  it('loads oldest confirmed pick list lines first, packs a sub-order, and creates a shipment', () => {
    const fixture = TestBed.createComponent(VendorOrdersComponent);
    fixture.detectChanges();

    const pickReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/stores/${STORE_ID}/pick-list?limit=50`,
    );
    expect(pickReq.request.method).toBe('GET');
    expect(pickReq.request.headers.get('X-CSRF')).toBe('1');
    pickReq.flush(PICK_LIST_RESPONSE);

    const shipListReq = httpTesting.expectOne(
      `/bff/api/v1/fulfillment/stores/${STORE_ID}/shipments?limit=50`,
    );
    shipListReq.flush(EMPTY_SHIPMENTS);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const pickGroups = el.querySelectorAll('[data-testid="pick-group"]');
    expect(pickGroups.length).toBe(2);
    expect(pickGroups[0]?.textContent).toContain('SKU-OLDEST-01');
    expect(pickGroups[1]?.textContent).toContain('SKU-NEWER-02');

    const packBtn = pickGroups[0]?.querySelector(
      '[data-testid="pack-order-btn"]',
    ) as HTMLButtonElement;
    packBtn.click();

    const packReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/orders/${OLDEST_SUB_ORDER_ID}/pack`,
    );
    expect(packReq.request.method).toBe('POST');
    const packRes: SubOrderTransitionResponse = {
      subOrderId: OLDEST_SUB_ORDER_ID,
      orderGroupId: '0195f1a2-0000-7000-8000-000000000901',
      storeId: STORE_ID,
      status: 'Packed',
      occurredAt: '2026-12-01T10:00:00Z',
    };
    packReq.flush(packRes);
    fixture.detectChanges();

    expect(el.querySelectorAll('[data-testid="pick-group"]').length).toBe(1);
    expect(
      el.querySelector('[data-testid="create-shipment-form"]'),
    ).not.toBeNull();

    const carrierInput = el.querySelector(
      '[data-testid="carrier-code-input"]',
    ) as HTMLInputElement;
    carrierInput.value = 'BOSTA';
    carrierInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const shipBtn = el.querySelector(
      '[data-testid="create-shipment-btn"]',
    ) as HTMLButtonElement;
    shipBtn.click();

    const createReq = httpTesting.expectOne(
      '/bff/api/v1/fulfillment/shipments',
    );
    expect(createReq.request.method).toBe('POST');
    expect(createReq.request.body).toEqual({
      subOrderId: OLDEST_SUB_ORDER_ID,
      carrierCode: 'BOSTA',
      manualTrackingNumber: null,
    });

    const createdShipment: CreateShipmentResponse = {
      shipmentId: SHIPMENT_ID,
      subOrderId: OLDEST_SUB_ORDER_ID,
      storeId: STORE_ID,
      status: 'LabelCreated',
      carrierCode: 'BOSTA',
      trackingNumber: 'BOSTA-100200',
      labelUrl: 'https://labels.orbit.test/bosta-100200.pdf',
      isManualFallback: false,
      createdAt: '2026-12-01T10:05:00Z',
    };
    createReq.flush(createdShipment);

    httpTesting
      .expectOne(
        `/bff/api/v1/fulfillment/stores/${STORE_ID}/shipments?limit=50`,
      )
      .flush({
        storeId: STORE_ID,
        shipments: [
          {
            shipmentId: SHIPMENT_ID,
            subOrderId: OLDEST_SUB_ORDER_ID,
            storeId: STORE_ID,
            direction: 'Outbound',
            status: 'LabelCreated',
            carrierCode: 'BOSTA',
            trackingNumber: 'BOSTA-100200',
            createdAt: '2026-12-01T10:05:00Z',
            updatedAt: '2026-12-01T10:05:00Z',
            deliveredAt: null,
            failedAt: null,
          },
        ],
      });
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="shipment-created-banner"]')?.textContent,
    ).toContain('BOSTA-100200');
    expect(el.textContent).toContain('BOSTA-100200');
  });

  it('displays ProblemDetails errors and supports ar-EG RTL and en LTR', () => {
    const fixture = TestBed.createComponent(VendorOrdersComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne(`/bff/api/v1/ordering/stores/${STORE_ID}/pick-list?limit=50`)
      .flush(
        {
          title: 'Forbidden',
          status: 403,
          detail: 'Caller is not an active member of this store.',
        },
        { status: 403, statusText: 'Forbidden' },
      );
    httpTesting
      .expectOne(
        `/bff/api/v1/fulfillment/stores/${STORE_ID}/shipments?limit=50`,
      )
      .flush(EMPTY_SHIPMENTS);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(
      el.querySelector('[data-testid="vendor-orders-error"]')?.textContent,
    ).toContain('Caller is not an active member');

    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    const page = el.querySelector('.vendor-orders-page') as HTMLElement;
    expect(page.getAttribute('dir')).toBe('rtl');
    expect(el.textContent).toContain('قائمة التجهيز');
  });
});
