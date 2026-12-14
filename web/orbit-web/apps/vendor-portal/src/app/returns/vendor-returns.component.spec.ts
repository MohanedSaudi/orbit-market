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
  ListVendorPickListResponse,
  ListVendorShipmentsResponse,
} from '../orders/vendor-orders.models';
import {
  CancelOrderLineResponse,
  GetDamagedStockResponse,
  InspectionResultDto,
  ListVendorReturnsResponse,
  VendorReturnRequestItem,
} from './vendor-returns.models';
import { VendorReturnsComponent } from './vendor-returns.component';

const STORE_ID = '0195f1a2-0000-7000-8000-000000000010';
const ORDER_GROUP_ID = '0195f1a2-0000-7000-8000-000000000900';
const SUB_ORDER_REQ_1 = '0195f1a2-0000-7000-8000-000000000101';
const SUB_ORDER_REQ_2 = '0195f1a2-0000-7000-8000-000000000102';
const SUB_ORDER_APPROVED = '0195f1a2-0000-7000-8000-000000000103';
const SUB_ORDER_PICK = '0195f1a2-0000-7000-8000-000000000104';
const ORDER_LINE_ID = '0195f1a2-0000-7000-8000-000000000801';
const SKU_ID = '0195f1a2-0000-7000-8000-000000000701';
const STOCK_ITEM_ID = '0195f1a2-0000-7000-8000-000000000601';
const RETURN_REQ_1 = '0195f1a2-0000-7000-8000-000000000301';
const RETURN_REQ_2 = '0195f1a2-0000-7000-8000-000000000302';
const RETURN_APPROVED = '0195f1a2-0000-7000-8000-000000000303';
const RETURN_SHIPMENT_ID = '0195f1a2-0000-7000-8000-000000000401';

function makeReturn(
  overrides: Partial<VendorReturnRequestItem> & {
    returnRequestId: string;
    subOrderId: string;
    status: string;
  },
): VendorReturnRequestItem {
  return {
    orderGroupId: ORDER_GROUP_ID,
    buyerId: 'buyer-1',
    storeId: STORE_ID,
    reason: 'Defective',
    details: 'Screen flicker',
    photoUrls: ['https://cdn.orbit.eg/returns/p1.jpg'],
    maxRefundableMinorUnits: 50000,
    refundMinorUnits: null,
    currencyCode: 'EGP',
    requestedAt: '2026-12-06T09:00:00Z',
    approvedAt: null,
    rejectedAt: null,
    rejectionReason: null,
    completedAt: null,
    resolutionNote: null,
    ...overrides,
  };
}

const INITIAL_RETURNS: ListVendorReturnsResponse = {
  storeId: STORE_ID,
  returns: [
    makeReturn({
      returnRequestId: RETURN_REQ_1,
      subOrderId: SUB_ORDER_REQ_1,
      status: 'Requested',
    }),
    makeReturn({
      returnRequestId: RETURN_REQ_2,
      subOrderId: SUB_ORDER_REQ_2,
      status: 'Requested',
      reason: 'ChangedMind',
    }),
    makeReturn({
      returnRequestId: RETURN_APPROVED,
      subOrderId: SUB_ORDER_APPROVED,
      status: 'Approved',
      approvedAt: '2026-12-06T10:00:00Z',
    }),
  ],
};

const INITIAL_PICK_LIST: ListVendorPickListResponse = {
  storeId: STORE_ID,
  lines: [
    {
      subOrderId: SUB_ORDER_PICK,
      orderGroupId: ORDER_GROUP_ID,
      orderLineId: ORDER_LINE_ID,
      skuId: SKU_ID,
      skuCode: 'SKU-OOS-01',
      quantity: 2,
      placedAt: '2026-12-06T08:00:00Z',
      confirmedAt: '2026-12-06T08:05:00Z',
    },
  ],
};

const INITIAL_SHIPMENTS: ListVendorShipmentsResponse = {
  storeId: STORE_ID,
  shipments: [
    {
      shipmentId: RETURN_SHIPMENT_ID,
      subOrderId: SUB_ORDER_APPROVED,
      storeId: STORE_ID,
      direction: 'Return',
      status: 'InTransit',
      carrierCode: 'BOSTA',
      trackingNumber: 'RET-BOSTA-100',
      createdAt: '2026-12-06T10:05:00Z',
      updatedAt: '2026-12-06T10:05:00Z',
      deliveredAt: null,
      failedAt: null,
    },
  ],
};

const EMPTY_DAMAGED: GetDamagedStockResponse = {
  storeId: STORE_ID,
  items: [],
};

describe('VendorReturnsComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [VendorReturnsComponent],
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

  function flushInitialLoads(): void {
    httpTesting
      .expectOne(`/bff/api/v1/ordering/stores/${STORE_ID}/returns?limit=50`)
      .flush(INITIAL_RETURNS);
    httpTesting
      .expectOne(`/bff/api/v1/ordering/stores/${STORE_ID}/pick-list?limit=50`)
      .flush(INITIAL_PICK_LIST);
    httpTesting
      .expectOne(
        `/bff/api/v1/fulfillment/stores/${STORE_ID}/shipments?limit=50`,
      )
      .flush(INITIAL_SHIPMENTS);
    httpTesting
      .expectOne(
        `/bff/api/v1/inventory/stores/${STORE_ID}/damaged-stock?limit=50`,
      )
      .flush(EMPTY_DAMAGED);
  }

  it('approves and rejects Requested returns via BFF with required rejection reason', () => {
    const fixture = TestBed.createComponent(VendorReturnsComponent);
    fixture.detectChanges();
    flushInitialLoads();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('[data-testid="return-card"]').length).toBe(3);

    // Approve first return
    const approveBtn = el.querySelector(
      `[data-testid="approve-return-${RETURN_REQ_1}"]`,
    ) as HTMLButtonElement;
    approveBtn.click();

    const approveReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/returns/${RETURN_REQ_1}/approve`,
    );
    expect(approveReq.request.method).toBe('POST');
    expect(approveReq.request.headers.get('X-CSRF')).toBe('1');
    approveReq.flush(
      makeReturn({
        returnRequestId: RETURN_REQ_1,
        subOrderId: SUB_ORDER_REQ_1,
        status: 'Approved',
        approvedAt: '2026-12-06T12:00:00Z',
      }),
    );
    fixture.detectChanges();

    // Reject second return with reason
    const rejectInput = el.querySelector(
      `[data-testid="reject-reason-${RETURN_REQ_2}"]`,
    ) as HTMLInputElement;
    rejectInput.value = 'Item shows buyer misuse';
    rejectInput.dispatchEvent(new Event('input'));

    const rejectBtn = el.querySelector(
      `[data-testid="reject-return-${RETURN_REQ_2}"]`,
    ) as HTMLButtonElement;
    rejectBtn.click();

    const rejectReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/returns/${RETURN_REQ_2}/reject`,
    );
    expect(rejectReq.request.method).toBe('POST');
    expect(rejectReq.request.body).toEqual({
      rejectionReason: 'Item shows buyer misuse',
    });
    rejectReq.flush(
      makeReturn({
        returnRequestId: RETURN_REQ_2,
        subOrderId: SUB_ORDER_REQ_2,
        status: 'Rejected',
        rejectedAt: '2026-12-06T12:05:00Z',
        rejectionReason: 'Item shows buyer misuse',
      }),
    );
    fixture.detectChanges();

    expect(el.textContent).toContain('Rejected');
  });

  it('records Good/Damaged inspection and completes Approved return', () => {
    const fixture = TestBed.createComponent(VendorReturnsComponent);
    fixture.detectChanges();
    flushInitialLoads();
    fixture.detectChanges();

    const component = fixture.componentInstance;
    component.setInspectDraft(RETURN_APPROVED, {
      stockItemId: STOCK_ITEM_ID,
      quantity: '1',
      condition: 'Damaged',
      notes: 'Cracked casing',
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const inspectBtn = el.querySelector(
      `[data-testid="inspect-submit-${RETURN_APPROVED}"]`,
    ) as HTMLButtonElement;
    inspectBtn.click();

    const inspectReq = httpTesting.expectOne(
      `/bff/api/v1/inventory/returns/${SUB_ORDER_APPROVED}/inspect`,
    );
    expect(inspectReq.request.method).toBe('POST');
    expect(inspectReq.request.body).toEqual({
      stockItemId: STOCK_ITEM_ID,
      quantity: 1,
      condition: 'Damaged',
      notes: 'Cracked casing',
    });

    const inspectionResult: InspectionResultDto = {
      inspectionResultId: '0195f1a2-0000-7000-8000-000000000501',
      shipmentId: RETURN_SHIPMENT_ID,
      subOrderId: SUB_ORDER_APPROVED,
      storeId: STORE_ID,
      status: 'Damaged',
      stockItemId: STOCK_ITEM_ID,
      skuId: SKU_ID,
      quantity: 1,
      condition: 'Damaged',
      notes: 'Cracked casing',
      receivedAt: '2026-12-06T11:00:00Z',
      inspectedAt: '2026-12-06T12:10:00Z',
    };
    inspectReq.flush(inspectionResult);

    // Refreshes damaged stock ledger when Damaged is recorded
    httpTesting
      .expectOne(
        `/bff/api/v1/inventory/stores/${STORE_ID}/damaged-stock?limit=50`,
      )
      .flush({
        storeId: STORE_ID,
        items: [
          {
            damagedStockEntryId: '0195f1a2-0000-7000-8000-000000000502',
            inspectionResultId: inspectionResult.inspectionResultId,
            stockItemId: STOCK_ITEM_ID,
            storeId: STORE_ID,
            skuId: SKU_ID,
            warehouseId: '0195f1a2-0000-7000-8000-000000000503',
            subOrderId: SUB_ORDER_APPROVED,
            shipmentId: RETURN_SHIPMENT_ID,
            quantity: 1,
            notes: 'Cracked casing',
            recordedByUserId: 'vendor-1',
            recordedAt: '2026-12-06T12:10:00Z',
          },
        ],
      });
    fixture.detectChanges();

    expect(
      el.querySelector(`[data-testid="inspection-result-${RETURN_APPROVED}"]`)
        ?.textContent,
    ).toContain('Damaged');

    // Complete return
    const completeBtn = el.querySelector(
      `[data-testid="complete-return-${RETURN_APPROVED}"]`,
    ) as HTMLButtonElement;
    completeBtn.click();

    const completeReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/returns/${RETURN_APPROVED}/complete`,
    );
    expect(completeReq.request.method).toBe('POST');
    completeReq.flush(
      makeReturn({
        returnRequestId: RETURN_APPROVED,
        subOrderId: SUB_ORDER_APPROVED,
        status: 'Completed',
        refundMinorUnits: 50000,
        completedAt: '2026-12-06T12:15:00Z',
      }),
    );
    fixture.detectChanges();

    expect(el.textContent).toContain('Completed');
  });

  it('cancels out-of-stock order line and renders ar-EG RTL layout', () => {
    const fixture = TestBed.createComponent(VendorReturnsComponent);
    fixture.detectChanges();
    flushInitialLoads();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const reasonInput = el.querySelector(
      `[data-testid="cancel-line-reason-${ORDER_LINE_ID}"]`,
    ) as HTMLInputElement;
    reasonInput.value = 'SKU out of stock in Cairo warehouse';
    reasonInput.dispatchEvent(new Event('input'));

    const cancelBtn = el.querySelector(
      `[data-testid="cancel-line-btn-${ORDER_LINE_ID}"]`,
    ) as HTMLButtonElement;
    cancelBtn.click();

    const cancelReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/orders/${SUB_ORDER_PICK}/lines/${ORDER_LINE_ID}/cancel`,
    );
    expect(cancelReq.request.method).toBe('POST');
    expect(cancelReq.request.headers.get('X-CSRF')).toBe('1');
    expect(cancelReq.request.body).toEqual({
      reason: 'SKU out of stock in Cairo warehouse',
    });

    const cancelResponse: CancelOrderLineResponse = {
      subOrderId: SUB_ORDER_PICK,
      orderGroupId: ORDER_GROUP_ID,
      orderLineId: ORDER_LINE_ID,
      storeId: STORE_ID,
      skuId: SKU_ID,
      quantity: 2,
      cancelledLineMinorUnits: 40000,
      remainingSubtotalMinorUnits: 60000,
      remainingTotalMinorUnits: 65000,
      currencyCode: 'EGP',
      subOrderStatus: 'Confirmed',
      reason: 'SKU out of stock in Cairo warehouse',
      cancelledAt: '2026-12-06T12:20:00Z',
    };
    cancelReq.flush(cancelResponse);
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="line-cancel-success"]'),
    ).not.toBeNull();
    expect(
      el.querySelector(`[data-testid="pick-line-${ORDER_LINE_ID}"]`),
    ).toBeNull();

    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    const section = el.querySelector('.vendor-returns') as HTMLElement;
    expect(section.getAttribute('dir')).toBe('rtl');
    expect(section.textContent).toContain('المرتجعات وإلغاء البنود');
  });
});
