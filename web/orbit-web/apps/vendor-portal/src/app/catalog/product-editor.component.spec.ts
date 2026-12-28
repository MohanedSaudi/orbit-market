import { DOCUMENT } from '@angular/common';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  provideRouter,
  Router,
  withComponentInputBinding,
} from '@angular/router';
import {
  AuthStore,
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { GetCategoryTreeResponse } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { CATALOG_ROUTES } from './catalog.routes';
import { ProductEditorComponent } from './product-editor.component';

const MOCK_CATEGORY_TREE: GetCategoryTreeResponse = {
  categories: [
    {
      id: 'cat-electronics',
      name: { ar: 'إلكترونيات', en: 'Electronics' },
      slug: 'electronics',
      parentId: null,
      isActive: true,
      attributeTemplate: {
        definitions: [
          {
            key: 'warranty_months',
            label: { ar: 'فترة الضمان (أشهر)', en: 'Warranty (Months)' },
            dataType: 'number',
            isRequired: true,
            allowedValues: [],
          },
          {
            key: 'color',
            label: { ar: 'اللون', en: 'Color' },
            dataType: 'string',
            isRequired: false,
            allowedValues: ['Black', 'Silver'],
          },
        ],
      },
      children: [],
    },
  ],
};

describe('ProductEditorComponent', () => {
  let httpTesting: HttpTestingController;
  let localeService: LocaleService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ProductEditorComponent],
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

  function createComponent(storeId = 'store-1') {
    const fixture = TestBed.createComponent(ProductEditorComponent);
    fixture.componentRef.setInput('storeId', storeId);
    fixture.detectChanges();

    const treeReq = httpTesting.expectOne(
      (r) =>
        r.method === 'GET' && r.url === '/bff/api/v1/catalog/categories/tree',
    );
    treeReq.flush(MOCK_CATEGORY_TREE);
    fixture.detectChanges();
    return fixture;
  }

  function setInputValue(
    element: HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement,
    value: string,
  ): void {
    element.value = value;
    const eventName = element.tagName === 'SELECT' ? 'change' : 'input';
    element.dispatchEvent(new Event(eventName));
  }

  it('(a) loads category AttributeTemplate and renders mandatory/optional fields in EN and AR (RTL)', () => {
    const fixture = createComponent();
    const el: HTMLElement = fixture.nativeElement;

    const categorySelect = el.querySelector(
      '[data-testid="category-select"]',
    ) as HTMLSelectElement;
    setInputValue(categorySelect, 'cat-electronics');
    fixture.detectChanges();

    const warrantyLabel = el.querySelector(
      'label[for="attr-warranty_months"]',
    ) as HTMLLabelElement;
    const colorSelect = el.querySelector(
      '[data-testid="attr-input-color"]',
    ) as HTMLSelectElement;

    expect(warrantyLabel.textContent).toContain('Warranty (Months)');
    expect(warrantyLabel.textContent).toContain('*');
    expect(colorSelect).not.toBeNull();
    expect(colorSelect.options.length).toBe(3); // placeholder + Black + Silver

    // Switch to Arabic (RTL)
    localeService.setLocale('ar-EG');
    fixture.detectChanges();

    const rootSection = el.querySelector(
      '.orbit-product-editor',
    ) as HTMLElement;
    expect(rootSection.getAttribute('dir')).toBe('rtl');
    expect(warrantyLabel.textContent).toContain('فترة الضمان (أشهر)');
    expect(TestBed.inject(DOCUMENT).documentElement.dir).toBe('rtl');
  });

  it('(b) adding and removing variants validates unique SKUs', () => {
    const fixture = createComponent();
    const el: HTMLElement = fixture.nativeElement;

    const addBtn = el.querySelector(
      '[data-testid="add-variant-btn"]',
    ) as HTMLButtonElement;
    addBtn.click();
    addBtn.click();
    fixture.detectChanges();

    const sku0 = el.querySelector(
      '[data-testid="variant-sku-0"]',
    ) as HTMLInputElement;
    const sku1 = el.querySelector(
      '[data-testid="variant-sku-1"]',
    ) as HTMLInputElement;

    setInputValue(sku0, 'SKU-100');
    setInputValue(sku1, 'sku-100');
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="variant-sku-error-0"]')?.textContent,
    ).toBeTruthy();
    expect(
      el.querySelector('[data-testid="variant-sku-error-1"]')?.textContent,
    ).toBeTruthy();

    // Remove the duplicate variant -> error clears
    const removeBtn1 = el.querySelector(
      '[data-testid="remove-variant-1"]',
    ) as HTMLButtonElement;
    removeBtn1.click();
    fixture.detectChanges();

    expect(el.querySelector('[data-testid="variant-sku-error-0"]')).toBeNull();
    expect(el.querySelector('[data-testid="variant-sku-1"]')).toBeNull();
  });

  it('(c) submitting a draft with missing attributes maps 422 ProblemDetails violations inline per field', () => {
    const fixture = createComponent();
    const el: HTMLElement = fixture.nativeElement;

    setInputValue(
      el.querySelector('[data-testid="category-select"]') as HTMLSelectElement,
      'cat-electronics',
    );
    setInputValue(
      el.querySelector('[data-testid="slug-input"]') as HTMLInputElement,
      'smart-watch',
    );
    fixture.detectChanges();

    const submitBtn = el.querySelector(
      '[data-testid="submit-product-btn"]',
    ) as HTMLButtonElement;
    submitBtn.click();
    fixture.detectChanges();

    // Creates draft first
    const createReq = httpTesting.expectOne(
      '/bff/api/v1/catalog/stores/store-1/products',
    );
    expect(createReq.request.method).toBe('POST');
    createReq.flush(
      {
        productId: 'prod-123',
        storeId: 'store-1',
        categoryId: 'cat-electronics',
        title: { ar: '', en: '' },
        description: null,
        slug: 'smart-watch',
        brand: null,
        status: 'Draft',
        attributes: {},
        variants: [],
        media: [],
      },
      { status: 201, statusText: 'Created' },
    );

    // Then submits and gets 422 ProblemDetails
    const submitReq = httpTesting.expectOne(
      '/bff/api/v1/catalog/products/prod-123/submit',
    );
    expect(submitReq.request.method).toBe('POST');
    submitReq.flush(
      {
        type: 'https://orbit.market/errors/catalog.submission_validation_failed',
        title: 'Validation Failed',
        status: 422,
        detail: 'Product is missing required submission fields.',
        errors: {
          'title.ar': ['Arabic product title is required for Egypt launch.'],
          'attributes.warranty_months': [
            'Attribute warranty_months is required.',
          ],
          variants: [
            'At least one active variant with a unique SKU is required.',
          ],
        },
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="title-ar-error"]')?.textContent,
    ).toContain('Arabic product title is required for Egypt launch.');
    expect(
      el.querySelector('[data-testid="attr-error-warranty_months"]')
        ?.textContent,
    ).toContain('Attribute warranty_months is required.');
    expect(
      el.querySelector('[data-testid="variants-error"]')?.textContent,
    ).toContain('At least one active variant with a unique SKU is required.');
    expect(
      el.querySelector('[data-testid="product-status-badge"]')?.textContent,
    ).toContain('Draft');
  });

  it('(d) submitting a valid draft transitions status to Submitted', () => {
    const fixture = createComponent();
    const el: HTMLElement = fixture.nativeElement;

    setInputValue(
      el.querySelector('[data-testid="category-select"]') as HTMLSelectElement,
      'cat-electronics',
    );
    fixture.detectChanges();

    setInputValue(
      el.querySelector('[data-testid="title-ar-input"]') as HTMLInputElement,
      'ساعة ذكية',
    );
    setInputValue(
      el.querySelector('[data-testid="title-en-input"]') as HTMLInputElement,
      'Smart Watch',
    );
    setInputValue(
      el.querySelector('[data-testid="slug-input"]') as HTMLInputElement,
      'smart-watch',
    );
    setInputValue(
      el.querySelector(
        '[data-testid="attr-input-warranty_months"]',
      ) as HTMLInputElement,
      '12',
    );

    (
      el.querySelector('[data-testid="add-variant-btn"]') as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    setInputValue(
      el.querySelector('[data-testid="variant-sku-0"]') as HTMLInputElement,
      'SW-BLK-01',
    );
    setInputValue(
      el.querySelector(
        '[data-testid="variant-title-ar-0"]',
      ) as HTMLInputElement,
      'أسود',
    );
    setInputValue(
      el.querySelector(
        '[data-testid="variant-title-en-0"]',
      ) as HTMLInputElement,
      'Black',
    );
    fixture.detectChanges();

    (
      el.querySelector(
        '[data-testid="submit-product-btn"]',
      ) as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    const createReq = httpTesting.expectOne(
      '/bff/api/v1/catalog/stores/store-1/products',
    );
    createReq.flush(
      {
        productId: 'prod-999',
        storeId: 'store-1',
        categoryId: 'cat-electronics',
        title: { ar: 'ساعة ذكية', en: 'Smart Watch' },
        description: null,
        slug: 'smart-watch',
        brand: null,
        status: 'Draft',
        attributes: { warranty_months: '12' },
        variants: [
          {
            variantId: 'var-1',
            productId: 'prod-999',
            storeId: 'store-1',
            sku: 'SW-BLK-01',
            title: { ar: 'أسود', en: 'Black' },
            attributes: {},
            isActive: true,
          },
        ],
        media: [],
      },
      { status: 201, statusText: 'Created' },
    );

    const submitReq = httpTesting.expectOne(
      '/bff/api/v1/catalog/products/prod-999/submit',
    );
    submitReq.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();

    expect(
      el.querySelector('[data-testid="product-status-badge"]')?.textContent,
    ).toContain('Submitted');
  });

  it('(e) blocks draft creation when storeId is missing (never fires /stores//products) and binds route params when routed', async () => {
    const fixture = createComponent('');
    const el: HTMLElement = fixture.nativeElement;

    (
      el.querySelector('[data-testid="save-draft-btn"]') as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    httpTesting.expectNone('/bff/api/v1/catalog/stores//products');
    expect(
      el.querySelector('[data-testid="product-form-error"]')?.textContent,
    ).toContain('Store ID is required');

    // Entering Store ID manually allows creating draft
    const storeInput = el.querySelector(
      '[data-testid="store-id-input"]',
    ) as HTMLInputElement;
    expect(storeInput).not.toBeNull();
    setInputValue(storeInput, 'store-manual-9');
    fixture.detectChanges();

    (
      el.querySelector('[data-testid="save-draft-btn"]') as HTMLButtonElement
    ).click();
    const manualReq = httpTesting.expectOne(
      '/bff/api/v1/catalog/stores/store-manual-9/products',
    );
    manualReq.flush(
      {
        productId: 'prod-manual',
        storeId: 'store-manual-9',
        categoryId: '',
        title: { ar: '', en: '' },
        description: null,
        slug: '',
        brand: null,
        status: 'Draft',
        attributes: {},
        variants: [],
        media: [],
      },
      { status: 201, statusText: 'Created' },
    );

    // Verify route param binding via CATALOG_ROUTES + withComponentInputBinding()
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      providers: [
        provideRouter(
          [{ path: 'catalog', children: CATALOG_ROUTES }],
          withComponentInputBinding(),
        ),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
      ],
    }).compileComponents();

    const authStore = TestBed.inject(AuthStore);
    authStore.setAuthenticated({
      sub: 'v-1',
      email: 'vendor@orbit.eg',
      name: 'Vendor',
      sid: 'sid-1',
      acr: '1',
      authTime: '2026-12-05T10:00:00Z',
      roles: ['VendorOwner'],
    });
    const router = TestBed.inject(Router);
    const routedHttp = TestBed.inject(HttpTestingController);
    const routedStoreId = '0195f1a2-0000-7000-8000-000000000007';
    await router.navigateByUrl(`/catalog/stores/${routedStoreId}/products/new`);
    expect(router.url).toBe(`/catalog/stores/${routedStoreId}/products/new`);
    routedHttp.verify();
  });
});
