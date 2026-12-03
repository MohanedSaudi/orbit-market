import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthStore, csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import { CartResponse } from './cart.models';
import { CartStore, GUEST_CART_PENDING_MERGE_KEY } from './cart.store';

const VENDOR_A_ID = '11111111-1111-7111-8111-111111111111';
const VENDOR_B_ID = '22222222-2222-7222-8222-222222222222';
const SKU_1_ID = 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa';
const SKU_2_ID = 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb';

const GUEST_TWO_VENDOR_CART: CartResponse = {
  cartId: 'cccccccc-cccc-7ccc-8ccc-cccccccccccc',
  isGuest: true,
  status: 'Active',
  expiresAt: '2026-12-10T12:00:00Z',
  pricedAt: '2026-12-03T12:00:00Z',
  currencyCode: 'EGP',
  subtotalMinorUnits: 175000,
  items: [
    {
      cartItemId: 'item-1',
      skuId: SKU_1_ID,
      storeId: VENDOR_A_ID,
      skuCode: 'NILE-PHONE-01',
      quantity: 1,
      unitPriceMinorUnits: 125000,
      lineTotalMinorUnits: 125000,
      taxRate: 0.14,
      currencyCode: 'EGP',
      isPriceAvailable: true,
    },
    {
      cartItemId: 'item-2',
      skuId: SKU_2_ID,
      storeId: VENDOR_B_ID,
      skuCode: 'CAIRO-CASE-02',
      quantity: 2,
      unitPriceMinorUnits: 25000,
      lineTotalMinorUnits: 50000,
      taxRate: 0.14,
      currencyCode: 'EGP',
      isPriceAvailable: true,
    },
  ],
};

const MERGED_BUYER_CART: CartResponse = {
  ...GUEST_TWO_VENDOR_CART,
  cartId: 'dddddddd-dddd-7ddd-8ddd-dddddddddddd',
  isGuest: false,
  subtotalMinorUnits: 180000,
  items: [
    {
      ...GUEST_TWO_VENDOR_CART.items[0],
      unitPriceMinorUnits: 130000,
      lineTotalMinorUnits: 130000,
    },
    GUEST_TWO_VENDOR_CART.items[1],
  ],
};

describe('CartStore', () => {
  let store: CartStore;
  let authStore: AuthStore;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    window.sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    store = TestBed.inject(CartStore);
    authStore = TestBed.inject(AuthStore);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
    window.sessionStorage.clear();
  });

  it('loads a 2-vendor guest cart, groups items by storeId, and marks pending merge', () => {
    store.syncWithAuth().subscribe();

    const userReq = httpTesting.expectOne('/bff/user');
    userReq.flush(null, { status: 401, statusText: 'Unauthorized' });

    const cartReq = httpTesting.expectOne('/bff/api/v1/ordering/cart');
    expect(cartReq.request.method).toBe('GET');
    expect(cartReq.request.withCredentials).toBe(true);
    expect(cartReq.request.headers.get('X-CSRF')).toBe('1');
    cartReq.flush(GUEST_TWO_VENDOR_CART);

    expect(store.vendorCount()).toBe(2);
    expect(store.totalQuantity()).toBe(3);
    expect(store.subtotalMinorUnits()).toBe(175000);
    expect(store.vendorGroups().map((g) => g.storeId)).toEqual([
      VENDOR_A_ID,
      VENDOR_B_ID,
    ]);
    expect(window.sessionStorage.getItem(GUEST_CART_PENDING_MERGE_KEY)).toBe(
      '1',
    );
  });

  it('auto-merges guest cart once after buyer signs in and refreshes prices', () => {
    window.sessionStorage.setItem(GUEST_CART_PENDING_MERGE_KEY, '1');
    authStore.setAuthenticated({
      sub: 'buyer-1',
      email: 'buyer@orbit.eg',
      name: 'Omar Hassan',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-03T12:00:00Z',
      roles: ['Buyer'],
    });

    store.syncWithAuth().subscribe();

    const mergeReq = httpTesting.expectOne('/bff/api/v1/ordering/cart/merge');
    expect(mergeReq.request.method).toBe('POST');
    expect(mergeReq.request.withCredentials).toBe(true);
    expect(mergeReq.request.headers.get('X-CSRF')).toBe('1');
    mergeReq.flush(MERGED_BUYER_CART);

    expect(store.cart()?.isGuest).toBe(false);
    expect(store.subtotalMinorUnits()).toBe(180000);
    expect(store.mergedNotice()).toBe(true);
    expect(window.sessionStorage.getItem(GUEST_CART_PENDING_MERGE_KEY)).toBe(
      null,
    );

    // Subsequent sync performs a normal GET instead of re-merging.
    store.syncWithAuth().subscribe();
    const getReq = httpTesting.expectOne('/bff/api/v1/ordering/cart');
    expect(getReq.request.method).toBe('GET');
    getReq.flush(MERGED_BUYER_CART);
  });

  it('updates item quantity, removes item, and surfaces RFC 9457 ProblemDetails on error', () => {
    store.changeItemQuantity(SKU_1_ID, 3).subscribe();

    const putReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/cart/items/${SKU_1_ID}`,
    );
    expect(putReq.request.method).toBe('PUT');
    expect(putReq.request.body).toEqual({ quantity: 3 });
    putReq.flush(GUEST_TWO_VENDOR_CART);
    expect(store.problem()).toBeNull();

    store.removeItem(SKU_2_ID).subscribe({ error: () => undefined });
    const delReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/cart/items/${SKU_2_ID}`,
    );
    expect(delReq.request.method).toBe('DELETE');
    delReq.flush(
      {
        title: 'Conflict',
        status: 409,
        detail: 'Cart was updated concurrently.',
        traceId: 'trace-cart-409',
      },
      { status: 409, statusText: 'Conflict' },
    );

    expect(store.problem()?.traceId).toBe('trace-cart-409');
    expect(store.problem()?.detail).toBe('Cart was updated concurrently.');
  });
});
