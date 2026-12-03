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
import { csrfAndStepUpInterceptor } from '@orbit-web/shared/auth';
import { of } from 'rxjs';
import { CHECKOUT_POLL_CONFIG, CheckoutStatusDto } from './checkout.models';
import { CheckoutReturnComponent } from './checkout-return.component';

const ORDER_GROUP_ID = '99999999-9999-7999-8999-999999999999';
const SUB_ORDER_A = '11111111-1111-7111-8111-111111111111';
const SUB_ORDER_B = '22222222-2222-7222-8222-222222222222';

const PENDING_STATUS: CheckoutStatusDto = {
  orderGroupId: ORDER_GROUP_ID,
  buyerId: 'buyer-1',
  step: 'PaymentInitiated',
  grandTotalMinorUnits: 315000,
  currencyCode: 'EGP',
  paymentIntentId: '88888888-8888-7888-8888-888888888888',
  expiresAt: '2026-12-03T12:15:00Z',
  subOrderIds: [],
  failureReason: null,
};

const COMPLETED_STATUS: CheckoutStatusDto = {
  ...PENDING_STATUS,
  step: 'Completed',
  subOrderIds: [SUB_ORDER_A, SUB_ORDER_B],
};

const REJECTED_STATUS: CheckoutStatusDto = {
  ...PENDING_STATUS,
  step: 'Rejected',
  failureReason: '3DS authentication failed.',
};

describe('CheckoutReturnComponent', () => {
  let httpTesting: HttpTestingController;

  async function setup(orderGroupId: string | null): Promise<void> {
    window.sessionStorage.clear();

    await TestBed.configureTestingModule({
      imports: [CheckoutReturnComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        {
          provide: CHECKOUT_POLL_CONFIG,
          useValue: { intervalMs: 10, maxAttempts: 5 },
        },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({}),
              queryParamMap: convertToParamMap(
                orderGroupId ? { orderGroupId } : {},
              ),
            },
            queryParamMap: of(
              convertToParamMap(orderGroupId ? { orderGroupId } : {}),
            ),
          },
        },
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
  }

  afterEach(() => {
    httpTesting.verify();
    window.sessionStorage.clear();
  });

  it('polls OrderGroup status after 3DS return until Completed and lists both vendor sub-orders', async () => {
    await setup(ORDER_GROUP_ID);

    const fixture = TestBed.createComponent(CheckoutReturnComponent);
    fixture.detectChanges();

    // First poll returns PaymentInitiated (non-terminal).
    const req1 = httpTesting.expectOne(
      `/bff/api/v1/ordering/checkout/${ORDER_GROUP_ID}`,
    );
    expect(req1.request.headers.get('X-CSRF')).toBe('1');
    req1.flush(PENDING_STATUS);
    fixture.detectChanges();

    expect(
      (fixture.nativeElement as HTMLElement).querySelector(
        '[data-testid="checkout-return-polling"]',
      ),
    ).not.toBeNull();

    // Wait for next poll interval.
    await new Promise((resolve) => setTimeout(resolve, 25));

    const req2 = httpTesting.expectOne(
      `/bff/api/v1/ordering/checkout/${ORDER_GROUP_ID}`,
    );
    req2.flush(COMPLETED_STATUS);

    // Completed status refreshes cart.
    httpTesting.expectOne('/bff/api/v1/ordering/cart').flush({
      cartId: null,
      isGuest: false,
      status: 'Empty',
      expiresAt: null,
      pricedAt: '2026-12-03T12:01:00Z',
      currencyCode: null,
      subtotalMinorUnits: 0,
      items: [],
    });

    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(
      host.querySelectorAll('[data-testid="checkout-suborder-item"]').length,
    ).toBe(2);
    expect(host.textContent).toContain(SUB_ORDER_A);
    expect(host.textContent).toContain(SUB_ORDER_B);
    expect(host.textContent).toContain('3,150.00');

    // Wait beyond another interval to confirm polling stopped on terminal step.
    await new Promise((resolve) => setTimeout(resolve, 25));
    httpTesting.expectNone(`/bff/api/v1/ordering/checkout/${ORDER_GROUP_ID}`);
  });

  it('stops polling and shows failureReason when OrderGroup is Rejected', async () => {
    await setup(ORDER_GROUP_ID);

    const fixture = TestBed.createComponent(CheckoutReturnComponent);
    fixture.detectChanges();

    httpTesting
      .expectOne(`/bff/api/v1/ordering/checkout/${ORDER_GROUP_ID}`)
      .flush(REJECTED_STATUS);
    await fixture.whenStable();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    expect(
      host.querySelector('[data-testid="checkout-return-failed"]'),
    ).not.toBeNull();
    expect(host.textContent).toContain('3DS authentication failed.');

    await new Promise((resolve) => setTimeout(resolve, 25));
    httpTesting.expectNone(`/bff/api/v1/ordering/checkout/${ORDER_GROUP_ID}`);
  });
});
