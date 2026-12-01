import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { CatalogModerationApiClient } from './catalog-moderation-api.client';
import { ListVendorProductsResponse } from './catalog-moderation.models';

describe('CatalogModerationApiClient', () => {
  let api: CatalogModerationApiClient;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(CatalogModerationApiClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('lists submitted products for a store via GET /bff/api/v1/catalog/stores/{storeId}/products?status=Submitted', () => {
    let result: ListVendorProductsResponse | undefined;
    const mockResponse: ListVendorProductsResponse = {
      items: [
        {
          productId: 'prod-1',
          storeId: 'store-1',
          categoryId: 'cat-1',
          title: { ar: 'قهوة عربية', en: 'Arabic Coffee' },
          slug: 'arabic-coffee',
          brand: 'Orbit Roasters',
          status: 'Submitted',
          variantCount: 2,
          createdAt: '2026-12-01T10:00:00Z',
          updatedAt: '2026-12-01T10:05:00Z',
        },
      ],
      nextCursorCreatedAt: null,
      nextCursorId: null,
      hasMore: false,
    };

    api
      .listSubmittedProductsByStore('store-1', { limit: 20 })
      .subscribe((res) => {
        result = res;
      });

    const req = httpTesting.expectOne(
      (request) =>
        request.url === '/bff/api/v1/catalog/stores/store-1/products' &&
        request.params.get('status') === 'Submitted' &&
        request.params.get('limit') === '20',
    );
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush(mockResponse);

    expect(result).toEqual(mockResponse);
  });

  it('approves a product via POST /bff/api/v1/catalog/products/{id}/approve', () => {
    let completed = false;

    api.approveProduct('prod-1').subscribe({
      complete: () => {
        completed = true;
      },
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/catalog/products/prod-1/approve',
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({});
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });

  it('rejects a product via POST /bff/api/v1/catalog/products/{id}/reject', () => {
    let completed = false;

    api.rejectProduct('prod-1', 'Missing Arabic title').subscribe({
      complete: () => {
        completed = true;
      },
    });

    const req = httpTesting.expectOne(
      '/bff/api/v1/catalog/products/prod-1/reject',
    );
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.body).toEqual({ reason: 'Missing Arabic title' });
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });
});
