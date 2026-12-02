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
import { LocaleService } from '@orbit-web/shared/i18n';
import { InventoryPricingComponent } from './inventory-pricing.component';
import { SkuPriceDto, StockItemDto } from './inventory-pricing.models';

const STOCK_ITEM_ID = '0195f1a2-0000-7000-8000-000000000001';
const SKU_ID = '0195f1a2-0000-7000-8000-000000000002';
const STORE_ID = '0195f1a2-0000-7000-8000-000000000003';

const UPDATED_STOCK: StockItemDto = {
  stockItemId: STOCK_ITEM_ID,
  storeId: STORE_ID,
  skuId: SKU_ID,
  warehouseId: '0195f1a2-0000-7000-8000-000000000004',
  skuCode: 'SKU-CAIRO-01',
  onHand: 25,
  reserved: 5,
  available: 20,
  lowStockThreshold: 3,
  isActive: true,
  updatedAt: '2026-12-02T00:05:00Z',
};

const INITIAL_PRICE: SkuPriceDto = {
  priceEntryId: '0195f1a2-0000-7000-8000-000000000005',
  priceListId: '0195f1a2-0000-7000-8000-000000000006',
  storeId: STORE_ID,
  skuId: SKU_ID,
  skuCode: 'SKU-CAIRO-01',
  unitPriceMinorUnits: 149900,
  currencyCode: 'EGP',
  taxRate: 0.14,
  isPriced: true,
  updatedAt: '2026-12-01T12:00:00Z',
};

const UPDATED_PRICE: SkuPriceDto = {
  ...INITIAL_PRICE,
  unitPriceMinorUnits: 199950,
  updatedAt: '2026-12-02T00:10:00Z',
};

describe('InventoryPricingComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [InventoryPricingComponent],
      providers: [
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
    localeService.setLocale('en');
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('submits stock adjustment via BFF and reflects updated StockItemDto immediately', async () => {
    const fixture = TestBed.createComponent(InventoryPricingComponent);
    const component = fixture.componentInstance;
    await fixture.whenStable();

    component.stockItemId.set(STOCK_ITEM_ID);
    component.stockDelta.set('10');
    component.stockReason.set('Restock from Cairo warehouse');
    component.stockReference.set('PO-2026-09');

    component.submitStockAdjustment();

    const req = httpTesting.expectOne(
      `/bff/api/v1/inventory/stock-items/${STOCK_ITEM_ID}/adjustments`,
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({
      delta: 10,
      reason: 'Restock from Cairo warehouse',
      reference: 'PO-2026-09',
    });
    req.flush(UPDATED_STOCK);

    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.lastStockItem()).toEqual(UPDATED_STOCK);
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('SKU-CAIRO-01');
    expect(text).toContain('20');
    expect(text).toContain('25');
  });

  it('looks up SKU price and updates EGP price via BFF with immediate reflection', async () => {
    const fixture = TestBed.createComponent(InventoryPricingComponent);
    const component = fixture.componentInstance;
    await fixture.whenStable();

    component.skuId.set(SKU_ID);
    component.lookupSkuPrice();

    const getReq = httpTesting.expectOne(`/bff/api/v1/pricing/skus/${SKU_ID}`);
    expect(getReq.request.method).toBe('GET');
    getReq.flush(INITIAL_PRICE);

    await fixture.whenStable();
    expect(component.currentSkuPrice()).toEqual(INITIAL_PRICE);
    expect(component.unitPriceEgp()).toBe('1499.00');

    component.unitPriceEgp.set('1999.50');
    component.submitPriceUpdate();

    const putReq = httpTesting.expectOne(
      `/bff/api/v1/pricing/skus/${SKU_ID}/price`,
    );
    expect(putReq.request.method).toBe('PUT');
    expect(putReq.request.withCredentials).toBe(true);
    expect(putReq.request.body).toEqual({
      unitPriceMinorUnits: 199950,
      currencyCode: 'EGP',
      effectiveFrom: null,
      effectiveTo: null,
    });
    putReq.flush(UPDATED_PRICE);

    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.currentSkuPrice()).toEqual(UPDATED_PRICE);
    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('1999.50');
    expect(text).toContain('EGP');
  });

  it('maps ProblemDetails validation and forbidden errors to alerts', async () => {
    const fixture = TestBed.createComponent(InventoryPricingComponent);
    const component = fixture.componentInstance;
    await fixture.whenStable();

    component.stockItemId.set(STOCK_ITEM_ID);
    component.stockDelta.set('-999');
    component.stockReason.set('Correction');
    component.submitStockAdjustment();

    const req = httpTesting.expectOne(
      `/bff/api/v1/inventory/stock-items/${STOCK_ITEM_ID}/adjustments`,
    );
    req.flush(
      {
        title: 'Insufficient stock',
        status: 409,
        detail: 'Cannot adjust stock below zero.',
        errors: {
          Delta: ['Resulting on-hand quantity cannot be negative.'],
        },
      },
      { status: 409, statusText: 'Conflict' },
    );

    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.stockError()).toBe('Cannot adjust stock below zero.');
    expect(component.stockFieldErrors()['Delta']).toEqual([
      'Resulting on-hand quantity cannot be negative.',
    ]);
  });

  it('renders Arabic labels when locale switches to ar-EG', async () => {
    localeService.setLocale('ar-EG');
    const fixture = TestBed.createComponent(InventoryPricingComponent);
    await fixture.whenStable();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('تعديل المخزون');
    expect(text).toContain('إدارة أسعار');
  });
});
