import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { CatalogAuthoringApiClient } from './catalog-authoring-api.client';
import {
  CreateProductDraftRequest,
  GetCategoryTreeResponse,
  GetProductResponse,
  ProductSummaryDto,
  UpdateProductRequest,
} from './catalog-authoring.models';

describe('CatalogAuthoringApiClient', () => {
  let api: CatalogAuthoringApiClient;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(CatalogAuthoringApiClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('loads category tree via GET /bff/api/v1/catalog/categories/tree', () => {
    let result: GetCategoryTreeResponse | undefined;
    const mockResponse: GetCategoryTreeResponse = {
      categories: [
        {
          id: 'cat-1',
          name: { ar: 'إلكترونيات', en: 'Electronics' },
          slug: 'electronics',
          parentId: null,
          isActive: true,
          attributeTemplate: {
            definitions: [
              {
                key: 'brand_origin',
                label: { ar: 'بلد المنشأ', en: 'Country of Origin' },
                dataType: 'string',
                isRequired: true,
                allowedValues: [],
              },
            ],
          },
          children: [],
        },
      ],
    };

    api.getCategoryTree().subscribe((res) => {
      result = res;
    });

    const req = httpTesting.expectOne(
      (r) =>
        r.method === 'GET' &&
        r.url === '/bff/api/v1/catalog/categories/tree' &&
        r.params.get('includeInactive') === 'false',
    );
    req.flush(mockResponse);

    expect(result).toEqual(mockResponse);
  });

  it('creates a product draft via POST /bff/api/v1/catalog/stores/{storeId}/products', () => {
    let result: ProductSummaryDto | undefined;
    const payload: CreateProductDraftRequest = {
      categoryId: 'cat-1',
      titleAr: 'هاتف ذكي',
      titleEn: 'Smartphone',
      slug: 'smartphone',
      descriptionAr: null,
      descriptionEn: null,
      brand: 'Orbit',
      attributes: { color: 'black' },
      variants: [
        {
          sku: 'SKU-001',
          titleAr: 'أسود 128',
          titleEn: 'Black 128GB',
          attributes: {},
        },
      ],
    };
    const mockResponse: ProductSummaryDto = {
      productId: 'prod-1',
      storeId: 'store-1',
      categoryId: 'cat-1',
      title: { ar: 'هاتف ذكي', en: 'Smartphone' },
      description: null,
      slug: 'smartphone',
      brand: 'Orbit',
      status: 'Draft',
      attributes: { color: 'black' },
      variants: [],
      media: [],
    };

    api.createProductDraft('store-1', payload).subscribe((res) => {
      result = res;
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/catalog/stores/store-1/products',
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(payload);
    req.flush(mockResponse);

    expect(result).toEqual(mockResponse);
  });

  it('updates a product draft via PUT /bff/api/v1/catalog/products/{productId}', () => {
    let completed = false;
    const payload: UpdateProductRequest = {
      categoryId: 'cat-1',
      titleAr: 'هاتف محدث',
      titleEn: 'Updated Phone',
      slug: 'updated-phone',
      descriptionAr: null,
      descriptionEn: null,
      brand: 'Orbit',
      attributes: {},
      variants: [],
    };

    api.updateProduct('prod-1', payload).subscribe(() => {
      completed = true;
    });

    const req = httpTesting.expectOne('/bff/api/v1/catalog/products/prod-1');
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(payload);
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });

  it('submits a product draft via POST /bff/api/v1/catalog/products/{productId}/submit', () => {
    let completed = false;

    api.submitProduct('prod-1').subscribe(() => {
      completed = true;
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/catalog/products/prod-1/submit',
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({});
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });

  it('loads a single product via GET /bff/api/v1/catalog/products/{productId}', () => {
    let result: GetProductResponse | undefined;
    const mockResponse: GetProductResponse = {
      product: {
        productId: 'prod-1',
        storeId: 'store-1',
        categoryId: 'cat-1',
        title: { ar: 'قهوة', en: 'Coffee' },
        description: null,
        slug: 'coffee',
        brand: null,
        status: 'Draft',
        attributes: {},
        variants: [],
        media: [],
      },
    };

    api.getProduct('prod-1').subscribe((res) => {
      result = res;
    });

    const req = httpTesting.expectOne('/bff/api/v1/catalog/products/prod-1');
    expect(req.request.method).toBe('GET');
    req.flush(mockResponse);

    expect(result).toEqual(mockResponse);
  });
});
