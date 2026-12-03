import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import {
  AuthStore,
  BrowserNavigationService,
  csrfAndStepUpInterceptor,
} from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import { CartResponse } from './cart.models';
import { CartPageComponent } from './cart-page.component';
import { GUEST_CART_PENDING_MERGE_KEY } from './cart.store';

const VENDOR_A_ID = '11111111-1111-7111-8111-111111111111';
const VENDOR_B_ID = '22222222-2222-7222-8222-222222222222';
const SKU_1_ID = 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa';
const SKU_2_ID = 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb';

const TWO_VENDOR_GUEST_CART: CartResponse = {
  cartId: 'cccccccc-cccc-7ccc-8ccc-cccccccccccc',
  isGuest: true,
  status: 'Active',
  expiresAt: '2026-12-10T12:00:00Z',
  pricedAt: '2026-12-03T12:00:00Z',
  currencyCode: 'EGP',
  subtotalMinorUnits: 250000,
  items: [
    {
      cartItemId: 'item-1',
      skuId: SKU_1_ID,
      storeId: VENDOR_A_ID,
      skuCode: 'EG-SKU-1',
      quantity: 1,
      unitPriceMinorUnits: 150000,
      lineTotalMinorUnits: 150000,
      taxRate: 0.14,
      currencyCode: 'EGP',
      isPriceAvailable: true,
    },
    {
      cartItemId: 'item-2',
      skuId: SKU_2_ID,
      storeId: VENDOR_B_ID,
      skuCode: 'EG-SKU-2',
      quantity: 2,
      unitPriceMinorUnits: 50000,
      lineTotalMinorUnits: 100000,
      taxRate: 0.14,
      currencyCode: 'EGP',
      isPriceAvailable: true,
    },
  ],
};

describe('CartPageComponent', () => {
  let httpTesting: HttpTestingController;
  let navigatedUrl: string | null;

  beforeEach(async () => {
    window.sessionStorage.clear();
    navigatedUrl = null;

    await TestBed.configureTestingModule({
      imports: [CartPageComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        {
          provide: BrowserNavigationService,
          useValue: {
            navigateExternal: (url: string) => {
              navigatedUrl = url;
            },
            getCurrentRelativeUrl: () => '/cart',
          },
        },
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
    window.sessionStorage.clear();
  });

  it('renders 2-vendor guest cart in ar-EG and en with EGP totals and redirects guest to login for checkout', async () => {
    const fixture = TestBed.createComponent(CartPageComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/user')
      .flush(null, { status: 401, statusText: 'Unauthorized' });
    httpTesting
      .expectOne('/bff/api/v1/ordering/cart')
      .flush(TWO_VENDOR_GUEST_CART);
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(
      host.querySelectorAll('[data-testid="cart-vendor-group"]').length,
    ).toBe(2);
    expect(host.textContent).toContain('سلة التسوق');
    expect(host.textContent).toContain('2,500.00');

    TestBed.inject(LocaleService).setLocale('en');
    fixture.detectChanges();
    expect(host.textContent).toContain('Shopping Cart');
    expect(host.textContent).toContain('EGP');

    host
      .querySelector<HTMLButtonElement>('[data-testid="cart-guest-checkout"]')
      ?.click();

    expect(navigatedUrl).toBe('/bff/login?returnUrl=%2Fcheckout');
    expect(window.sessionStorage.getItem(GUEST_CART_PENDING_MERGE_KEY)).toBe(
      '1',
    );
  });

  it('auto-merges pending guest cart for signed-in buyer and supports quantity update', async () => {
    window.sessionStorage.setItem(GUEST_CART_PENDING_MERGE_KEY, '1');
    TestBed.inject(AuthStore).setAuthenticated({
      sub: 'buyer-1',
      email: 'buyer@orbit.eg',
      name: 'Nadia Ali',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-03T12:00:00Z',
      roles: ['Buyer'],
    });

    const fixture = TestBed.createComponent(CartPageComponent);
    fixture.detectChanges();

    const mergeReq = httpTesting.expectOne('/bff/api/v1/ordering/cart/merge');
    mergeReq.flush({ ...TWO_VENDOR_GUEST_CART, isGuest: false });
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(
      host.querySelector('[data-testid="cart-merged-banner"]'),
    ).not.toBeNull();
    expect(
      host.querySelector('[data-testid="cart-proceed-checkout"]'),
    ).not.toBeNull();

    host
      .querySelector<HTMLButtonElement>(`[data-testid="cart-inc-${SKU_1_ID}"]`)
      ?.click();

    const putReq = httpTesting.expectOne(
      `/bff/api/v1/ordering/cart/items/${SKU_1_ID}`,
    );
    expect(putReq.request.body).toEqual({ quantity: 2 });
    putReq.flush({ ...TWO_VENDOR_GUEST_CART, isGuest: false });
  });
});
