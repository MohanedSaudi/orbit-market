import { DOCUMENT } from '@angular/core';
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
import { MANDATORY_VENDOR_DOCUMENT_TYPES } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { VendorOnboardingComponent } from './vendor-onboarding.component';

function attachFileToInput(
  input: HTMLInputElement,
  fileName: string,
  contentType = 'application/pdf',
): void {
  const file = new File(['dummy-content'], fileName, { type: contentType });
  const fileList = {
    0: file,
    length: 1,
    item: (index: number) => (index === 0 ? file : null),
  } as unknown as FileList;
  Object.defineProperty(input, 'files', {
    value: fileList,
    configurable: true,
  });
  input.dispatchEvent(new Event('change'));
}

describe('VendorOnboardingComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [VendorOnboardingComponent],
      providers: [
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth({}),
      ],
    }).compileComponents();

    httpTesting = TestBed.inject(HttpTestingController);
    localeService = TestBed.inject(LocaleService);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('renders Arabic RTL by default and toggles cleanly to English LTR', async () => {
    const fixture = TestBed.createComponent(VendorOnboardingComponent);
    fixture.detectChanges();

    const doc = TestBed.inject(DOCUMENT);
    const el = fixture.nativeElement as HTMLElement;

    expect(doc.documentElement.lang).toBe('ar-EG');
    expect(doc.documentElement.dir).toBe('rtl');
    expect(el.textContent).toContain('طلب انضمام بائع جديد');
    expect(el.textContent).toContain('السجل التجاري');

    localeService.toggleLocale();
    await fixture.whenStable();

    expect(doc.documentElement.lang).toBe('en');
    expect(doc.documentElement.dir).toBe('ltr');
    expect(el.textContent).toContain('Vendor Onboarding Application');
    expect(el.textContent).toContain('Commercial Registration');
  });

  it('submits documents via BFF data-access service and displays Pending status on 201', async () => {
    localeService.setLocale('en');
    const fixture = TestBed.createComponent(VendorOnboardingComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const businessNameInput = el.querySelector<HTMLInputElement>(
      '[data-testid="business-name-input"]',
    );
    const businessNameArInput = el.querySelector<HTMLInputElement>(
      '[data-testid="business-name-ar-input"]',
    );

    expect(businessNameInput).not.toBeNull();
    expect(businessNameArInput).not.toBeNull();

    if (businessNameInput) {
      businessNameInput.value = 'Nile Roasters';
      businessNameInput.dispatchEvent(new Event('input'));
    }
    if (businessNameArInput) {
      businessNameArInput.value = 'محامص النيل';
      businessNameArInput.dispatchEvent(new Event('input'));
    }

    for (const docType of MANDATORY_VENDOR_DOCUMENT_TYPES) {
      const fileInput = el.querySelector<HTMLInputElement>(
        `[data-testid="doc-input-${docType}"]`,
      );
      expect(fileInput).not.toBeNull();
      if (fileInput) {
        attachFileToInput(fileInput, `${docType.toLowerCase()}.pdf`);
      }
    }

    fixture.detectChanges();
    const form = el.querySelector<HTMLFormElement>(
      '[data-testid="onboarding-form"]',
    );
    form?.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    const req = httpTesting.expectOne('/bff/api/v1/vendors/applications');
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.headers.get('X-CSRF')).toBe('1');
    expect(req.request.body).toEqual({
      businessName: 'Nile Roasters',
      businessNameAr: 'محامص النيل',
      documents: [
        {
          documentType: 'CommercialRegistration',
          fileName: 'commercialregistration.pdf',
          storageKey:
            'onboarding/CommercialRegistration/commercialregistration.pdf',
          contentType: 'application/pdf',
        },
        {
          documentType: 'TaxCard',
          fileName: 'taxcard.pdf',
          storageKey: 'onboarding/TaxCard/taxcard.pdf',
          contentType: 'application/pdf',
        },
        {
          documentType: 'NationalId',
          fileName: 'nationalid.pdf',
          storageKey: 'onboarding/NationalId/nationalid.pdf',
          contentType: 'application/pdf',
        },
        {
          documentType: 'BankAccountProof',
          fileName: 'bankaccountproof.pdf',
          storageKey: 'onboarding/BankAccountProof/bankaccountproof.pdf',
          contentType: 'application/pdf',
        },
      ],
    });

    req.flush(
      { applicationId: 'app-01950000-0000-7000-8000-000000000001' },
      { status: 201, statusText: 'Created' },
    );
    await fixture.whenStable();

    const statusBadge = el.querySelector(
      '[data-testid="application-status-badge"]',
    );
    expect(statusBadge?.textContent).toContain('Pending');
    expect(el.textContent).toContain(
      'app-01950000-0000-7000-8000-000000000001',
    );
  });

  it('renders inline per-document errors when server returns 422 ProblemDetails', async () => {
    localeService.setLocale('en');
    const fixture = TestBed.createComponent(VendorOnboardingComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const businessNameInput = el.querySelector<HTMLInputElement>(
      '[data-testid="business-name-input"]',
    );
    if (businessNameInput) {
      businessNameInput.value = 'Nile Roasters';
      businessNameInput.dispatchEvent(new Event('input'));
    }

    // Upload only NationalId and BankAccountProof, leaving CommercialRegistration and TaxCard missing
    const nationalIdInput = el.querySelector<HTMLInputElement>(
      '[data-testid="doc-input-NationalId"]',
    );
    if (nationalIdInput) {
      attachFileToInput(nationalIdInput, 'id.png', 'image/png');
    }
    const bankInput = el.querySelector<HTMLInputElement>(
      '[data-testid="doc-input-BankAccountProof"]',
    );
    if (bankInput) {
      attachFileToInput(bankInput, 'bank.pdf');
    }

    fixture.detectChanges();
    const form = el.querySelector<HTMLFormElement>(
      '[data-testid="onboarding-form"]',
    );
    form?.dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    const req = httpTesting.expectOne('/bff/api/v1/vendors/applications');
    req.flush(
      {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.21',
        title: 'Unprocessable Entity',
        status: 422,
        detail:
          'Cannot submit application; missing mandatory documents: CommercialRegistration, TaxCard.',
        code: 'Vendors.Application.MissingMandatoryDocuments',
        errors: {
          CommercialRegistration: [
            "Mandatory document 'CommercialRegistration' is required.",
          ],
          TaxCard: ["Mandatory document 'TaxCard' is required."],
        },
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );
    await fixture.whenStable();

    const crError = el.querySelector(
      '[data-testid="doc-error-CommercialRegistration"]',
    );
    const taxError = el.querySelector('[data-testid="doc-error-TaxCard"]');
    const idError = el.querySelector('[data-testid="doc-error-NationalId"]');
    const bankError = el.querySelector(
      '[data-testid="doc-error-BankAccountProof"]',
    );

    expect(crError?.textContent).toContain(
      "Mandatory document 'CommercialRegistration' is required.",
    );
    expect(taxError?.textContent).toContain(
      "Mandatory document 'TaxCard' is required.",
    );
    expect(idError).toBeNull();
    expect(bankError).toBeNull();
  });
});
