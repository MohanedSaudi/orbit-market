import {
  HttpHeaders,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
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
  BrowserNavigationService,
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { LocaleService } from '@orbit-web/shared/i18n';
import { ChangeBankDetailsResponse } from './vendor-payouts.models';
import { BankDetailsComponent } from './bank-details.component';

const STORE_ID = '0195f1a2-0000-7000-8000-000000000010';
const VALID_EG_IBAN = 'EG380019000500000000263180002';

const BANK_DETAILS_RESPONSE: ChangeBankDetailsResponse = {
  bankAccountId: '0195f1a2-0000-7000-8000-000000000999',
  vendorId: STORE_ID,
  accountHolderName: 'Nile Craft LLC',
  bankName: 'CIB Egypt',
  maskedIban: 'EG38****0002',
  swiftBic: 'CIBEEGCX',
  currencyCode: 'EGP',
  coolingOffUntil: '2026-12-09T20:15:00Z',
  isInCoolingOff: true,
  updatedAt: '2026-12-06T20:15:00Z',
};

describe('BankDetailsComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;
  let navigatedUrls: string[];

  beforeEach(async () => {
    navigatedUrls = [];
    const mockNavigation: Pick<
      BrowserNavigationService,
      'navigateExternal' | 'getCurrentRelativeUrl'
    > = {
      navigateExternal: (url: string) => {
        navigatedUrls.push(url);
      },
      getCurrentRelativeUrl: () => `/payouts/${STORE_ID}`,
    };

    await TestBed.configureTestingModule({
      imports: [BankDetailsComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
        { provide: BrowserNavigationService, useValue: mockNavigation },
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

  function fillForm(el: HTMLElement): void {
    const setInput = (testId: string, value: string): void => {
      const input = el.querySelector(
        `[data-testid="${testId}"]`,
      ) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    };

    setInput('account-holder-input', 'Nile Craft LLC');
    setInput('bank-name-input', 'CIB Egypt');
    setInput('iban-input', VALID_EG_IBAN);
    setInput('swift-bic-input', 'CIBEEGCX');
  }

  it('triggers BFF step-up MFA challenge on 401 and renders cooling-off badge after step-up save in EN and AR', () => {
    const fixture = TestBed.createComponent(BankDetailsComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    fillForm(el);
    fixture.detectChanges();

    const submitBtn = el.querySelector(
      '[data-testid="save-bank-details-btn"]',
    ) as HTMLButtonElement;
    submitBtn.click();

    const stepUpReq = httpTesting.expectOne(
      `/bff/api/v1/payments/vendors/${STORE_ID}/bank-details`,
    );
    expect(stepUpReq.request.method).toBe('PUT');
    expect(stepUpReq.request.headers.get('X-CSRF')).toBe('1');
    expect(stepUpReq.request.withCredentials).toBe(true);
    expect(stepUpReq.request.body).toEqual({
      accountHolderName: 'Nile Craft LLC',
      bankName: 'CIB Egypt',
      iban: VALID_EG_IBAN,
      swiftBic: 'CIBEEGCX',
      currencyCode: 'EGP',
    });

    stepUpReq.flush(
      {
        type: 'https://orbit.market/problems/insufficient-user-authentication',
        title: 'Step-up authentication required',
        status: 401,
        error: 'insufficient_user_authentication',
      },
      {
        status: 401,
        statusText: 'Unauthorized',
        headers: new HttpHeaders({
          'WWW-Authenticate':
            'Bearer error="insufficient_user_authentication", acr_values="2", max_age="300"',
        }),
      },
    );
    fixture.detectChanges();

    expect(navigatedUrls).toEqual([
      `/bff/login?acr_values=2&max_age=300&returnUrl=%2Fpayouts%2F${STORE_ID}`,
    ]);
    expect(
      el.querySelector('[data-testid="step-up-banner"]')?.textContent,
    ).toContain('MFA verification');

    // Resubmit after completing MFA step-up
    submitBtn.click();

    const retryReq = httpTesting.expectOne(
      `/bff/api/v1/payments/vendors/${STORE_ID}/bank-details`,
    );
    retryReq.flush(BANK_DETAILS_RESPONSE);
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="step-up-banner"]')).toBeNull();
    const coolingOffBadge = el.querySelector(
      '[data-testid="cooling-off-badge"]',
    );
    expect(coolingOffBadge?.textContent).toContain('Cooling-off active');
    expect(
      el
        .querySelector('[data-testid="bank-details-summary"] time')
        ?.getAttribute('datetime'),
    ).toBe('2026-12-09T20:15:00Z');
    expect(el.textContent).toContain('EG38****0002');

    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    const page = el.querySelector('.vendor-payouts-page') as HTMLElement;
    expect(page.getAttribute('dir')).toBe('rtl');
    expect(coolingOffBadge?.textContent).toContain('فترة التهدئة نشطة');
  });

  it('displays ProblemDetails errors for non-step-up failures without redirecting to MFA', () => {
    const fixture = TestBed.createComponent(BankDetailsComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    fillForm(el);
    fixture.detectChanges();

    (
      el.querySelector(
        '[data-testid="save-bank-details-btn"]',
      ) as HTMLButtonElement
    ).click();

    httpTesting
      .expectOne(`/bff/api/v1/payments/vendors/${STORE_ID}/bank-details`)
      .flush(
        {
          title: 'Validation Error',
          status: 400,
          detail: 'IBAN failed checksum validation.',
        },
        { status: 400, statusText: 'Bad Request' },
      );
    fixture.detectChanges();

    expect(navigatedUrls).toEqual([]);
    expect(el.querySelector('[data-testid="step-up-banner"]')).toBeNull();
    expect(
      el.querySelector('[data-testid="bank-details-error"]')?.textContent,
    ).toContain('IBAN failed checksum validation');
  });
});
