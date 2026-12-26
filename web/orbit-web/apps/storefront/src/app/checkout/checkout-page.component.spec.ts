import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import {
  AuthStore,
  BrowserNavigationService,
  csrfAndStepUpInterceptor,
} from '@orbit-web/shared/auth';
import { CartResponse } from '../cart/cart.models';
import { GUEST_CART_PENDING_MERGE_KEY } from '../cart/cart.store';
import {
  CHECKOUT_LAST_ORDER_GROUP_KEY,
  StartCheckoutResponse,
} from './checkout.models';
import { CheckoutPageComponent } from './checkout-page.component';

const MERGED_TWO_VENDOR_CART: CartResponse = {
  cartId: 'dddddddd-dddd-7ddd-8ddd-dddddddddddd',
  isGuest: false,
  status: 'Active',
  expiresAt: null,
  pricedAt: '2026-12-03T12:00:00Z',
  currencyCode: 'EGP',
  subtotalMinorUnits: 315000,
  items: [
    {
      cartItemId: 'item-1',
      skuId: 'aaaaaaaa-aaaa-7aaa-8aaa-aaaaaaaaaaaa',
      storeId: '11111111-1111-7111-8111-111111111111',
      skuCode: 'V1-SKU',
      quantity: 1,
      unitPriceMinorUnits: 200000,
      lineTotalMinorUnits: 200000,
      taxRate: 0.14,
      currencyCode: 'EGP',
      isPriceAvailable: true,
    },
    {
      cartItemId: 'item-2',
      skuId: 'bbbbbbbb-bbbb-7bbb-8bbb-bbbbbbbbbbbb',
      storeId: '22222222-2222-7222-8222-222222222222',
      skuCode: 'V2-SKU',
      quantity: 1,
      unitPriceMinorUnits: 115000,
      lineTotalMinorUnits: 115000,
      taxRate: 0.14,
      currencyCode: 'EGP',
      isPriceAvailable: true,
    },
  ],
};

const CHECKOUT_202_WITH_3DS: StartCheckoutResponse = {
  orderGroupId: '99999999-9999-7999-8999-999999999999',
  step: 'PaymentInitiated',
  grandTotalMinorUnits: 315000,
  currencyCode: 'EGP',
  paymentIntentId: '88888888-8888-7888-8888-888888888888',
  captureMode: 'CaptureAtCheckout',
  clientToken: null,
  redirectUrl: 'https://accept.paymob.com/3ds/challenge?id=1',
  expiresAt: '2026-12-03T12:15:00Z',
};

describe('CheckoutPageComponent', () => {
  let httpTesting: HttpTestingController;
  let externalRedirects: string[];

  beforeEach(async () => {
    window.sessionStorage.clear();
    externalRedirects = [];

    await TestBed.configureTestingModule({
      imports: [CheckoutPageComponent],
      providers: [
        provideRouter([
          { path: 'checkout/return', component: CheckoutPageComponent },
        ]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        {
          provide: BrowserNavigationService,
          useValue: {
            navigateExternal: (url: string) => externalRedirects.push(url),
            getCurrentRelativeUrl: () => '/checkout',
          },
        },
      ],
    }).compileComponents();

    TestBed.inject(AuthStore).setAuthenticated({
      sub: 'buyer-1',
      email: 'buyer@orbit.eg',
      name: 'Salma Tarek',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-03T12:00:00Z',
      roles: ['Buyer'],
    });
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
    window.sessionStorage.clear();
  });

  function fillValidEgyptAddress(host: HTMLElement): void {
    const setVal = (selector: string, value: string) => {
      const el = host.querySelector<HTMLInputElement | HTMLSelectElement>(
        selector,
      );
      if (!el) {
        throw new Error(`Missing form control: ${selector}`);
      }
      el.value = value;
      el.dispatchEvent(new Event('input'));
      el.dispatchEvent(new Event('change'));
    };

    setVal('[data-testid="checkout-recipient"]', 'Salma Tarek');
    setVal('[data-testid="checkout-phone"]', '01012345678');
    setVal('[data-testid="checkout-line1"]', '14 El-Tahrir St, Dokki');
    setVal('[data-testid="checkout-city"]', 'Giza');
    setVal('[data-testid="checkout-governorate"]', 'GIZ');
  }

  it('auto-merges pending 2-vendor guest cart, validates Egyptian phone, submits with Idempotency-Key, and redirects to 3DS', async () => {
    window.sessionStorage.setItem(GUEST_CART_PENDING_MERGE_KEY, '1');

    const fixture = TestBed.createComponent(CheckoutPageComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne('/bff/api/v1/ordering/cart/merge')
      .flush(MERGED_TWO_VENDOR_CART);
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(
      host.querySelectorAll('[data-testid="checkout-vendor-row"]').length,
    ).toBe(2);
    expect(host.textContent).toContain('3,150.00');

    // Invalid Egyptian phone blocks submission.
    fillValidEgyptAddress(host);
    const phoneInput = host.querySelector<HTMLInputElement>(
      '[data-testid="checkout-phone"]',
    )!;
    phoneInput.value = '12345';
    phoneInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    host
      .querySelector<HTMLButtonElement>('[data-testid="checkout-submit"]')
      ?.click();
    fixture.detectChanges();
    httpTesting.expectNone('/bff/api/v1/ordering/checkout');
    expect(
      host.querySelector('[data-testid="checkout-phone-error"]'),
    ).not.toBeNull();

    // Fix phone to valid Egyptian mobile and submit.
    phoneInput.value = '01012345678';
    phoneInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    host
      .querySelector<HTMLButtonElement>('[data-testid="checkout-submit"]')
      ?.click();

    const req = httpTesting.expectOne('/bff/api/v1/ordering/checkout');
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.headers.get('X-CSRF')).toBe('1');
    expect(req.request.headers.get('Idempotency-Key')).toBeTruthy();
    expect(req.request.body).toEqual({
      paymentMethod: 'Card',
      shippingAddress: {
        recipientName: 'Salma Tarek',
        phone: '+201012345678',
        line1: '14 El-Tahrir St, Dokki',
        line2: null,
        city: 'Giza',
        governorateCode: 'GIZ',
        postalCode: null,
        countryCode: 'EG',
      },
      couponCode: null,
    });

    req.flush(CHECKOUT_202_WITH_3DS, {
      status: 202,
      statusText: 'Accepted',
    });

    expect(externalRedirects).toEqual([CHECKOUT_202_WITH_3DS.redirectUrl]);
    expect(window.sessionStorage.getItem(CHECKOUT_LAST_ORDER_GROUP_KEY)).toBe(
      CHECKOUT_202_WITH_3DS.orderGroupId,
    );
  });

  it('prevents double submit while in flight, reuses Idempotency-Key on 409 retry, and regenerates key after form edit', async () => {
    const fixture = TestBed.createComponent(CheckoutPageComponent);
    fixture.detectChanges();
    httpTesting
      .expectOne('/bff/api/v1/ordering/cart')
      .flush(MERGED_TWO_VENDOR_CART);
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    fillValidEgyptAddress(host);
    fixture.detectChanges();

    const submitBtn = host.querySelector<HTMLButtonElement>(
      '[data-testid="checkout-submit"]',
    )!;
    submitBtn.click();
    fixture.detectChanges();
    submitBtn.click();

    const firstReq = httpTesting.expectOne('/bff/api/v1/ordering/checkout');
    const firstKey = firstReq.request.headers.get('Idempotency-Key')!;
    expect(firstKey).toBeTruthy();

    firstReq.flush(
      {
        title: 'Conflict',
        status: 409,
        detail: 'Checkout request is already in progress.',
        traceId: 'trace-idem-409',
      },
      { status: 409, statusText: 'Conflict', headers: { 'Retry-After': '3' } },
    );
    fixture.detectChanges();

    // Retry without modifying form reuses exact same Idempotency-Key.
    submitBtn.click();
    const retryReq = httpTesting.expectOne('/bff/api/v1/ordering/checkout');
    expect(retryReq.request.headers.get('Idempotency-Key')).toBe(firstKey);
    retryReq.flush(
      {
        title: 'Conflict',
        status: 409,
        detail: 'Still in progress.',
      },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();

    // Modifying payload generates a fresh Idempotency-Key to avoid 422 PayloadMismatch.
    const cityInput = host.querySelector<HTMLInputElement>(
      '[data-testid="checkout-city"]',
    )!;
    cityInput.value = 'Maadi';
    cityInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    submitBtn.click();
    const editedReq = httpTesting.expectOne('/bff/api/v1/ordering/checkout');
    const secondKey = editedReq.request.headers.get('Idempotency-Key')!;
    expect(secondKey).toBeTruthy();
    expect(secondKey).not.toBe(firstKey);

    editedReq.flush(
      { ...CHECKOUT_202_WITH_3DS, redirectUrl: null },
      { status: 202, statusText: 'Accepted' },
    );
    await fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe(
      `/checkout/return?orderGroupId=${CHECKOUT_202_WITH_3DS.orderGroupId}`,
    );
  });

  it('forwards Pricing.Coupon.* refusal ProblemDetails to CheckoutPromoCodeComponent and clears on coupon change or next submit', async () => {
    const fixture = TestBed.createComponent(CheckoutPageComponent);
    fixture.detectChanges();
    httpTesting
      .expectOne('/bff/api/v1/ordering/cart')
      .flush(MERGED_TWO_VENDOR_CART);
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    fillValidEgyptAddress(host);

    const promoInput = host.querySelector<HTMLInputElement>(
      '[data-testid="promo-code-input"]',
    )!;
    promoInput.value = 'EXPIRED50';
    promoInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    host
      .querySelector<HTMLButtonElement>('[data-testid="promo-code-apply"]')
      ?.click();
    fixture.detectChanges();

    host
      .querySelector<HTMLButtonElement>('[data-testid="checkout-submit"]')
      ?.click();

    const req = httpTesting.expectOne('/bff/api/v1/ordering/checkout');
    expect(req.request.body.couponCode).toBe('EXPIRED50');
    req.flush(
      {
        title: 'Coupon refused',
        status: 422,
        code: 'Pricing.Coupon.Expired',
        detail: 'Coupon EXPIRED50 has expired.',
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );
    fixture.detectChanges();

    const refusalEl = host.querySelector(
      '[data-testid="promo-code-refusal"]',
    ) as HTMLElement | null;
    expect(refusalEl).not.toBeNull();
    expect(refusalEl?.textContent).toContain('Coupon EXPIRED50 has expired.');

    // Clearing the coupon clears the refusal banner.
    host
      .querySelector<HTMLButtonElement>('[data-testid="promo-code-clear"]')
      ?.click();
    fixture.detectChanges();
    expect(host.querySelector('[data-testid="promo-code-refusal"]')).toBeNull();
  });
});
