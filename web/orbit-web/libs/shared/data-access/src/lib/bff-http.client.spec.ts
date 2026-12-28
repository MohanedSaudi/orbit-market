import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BffHttpClient } from './bff-http.client';

describe('BffHttpClient', () => {
  let client: BffHttpClient;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    client = TestBed.inject(BffHttpClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('prefixes relative endpoints with /bff/ and sends credentials', () => {
    let responseBody: { ok: boolean } | undefined;

    client.get<{ ok: boolean }>('catalog/health').subscribe((res) => {
      responseBody = res;
    });

    const req = httpTesting.expectOne('/bff/catalog/health');
    expect(req.request.method).toBe('GET');
    expect(req.request.withCredentials).toBe(true);
    req.flush({ ok: true });

    expect(responseBody).toEqual({ ok: true });
  });

  it('rejects absolute external URLs bypassing the BFF', () => {
    expect(() => client.get('https://api.example.com/orders')).toThrow(
      /must be relative to \/bff\//i,
    );
  });

  it('sends DELETE requests through /bff/ with credentials', () => {
    let completed = false;

    client.delete('api/identity/sessions/sess-1').subscribe({
      complete: () => {
        completed = true;
      },
    });

    const req = httpTesting.expectOne('/bff/api/identity/sessions/sess-1');
    expect(req.request.method).toBe('DELETE');
    expect(req.request.withCredentials).toBe(true);
    req.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
  });

  it('forwards custom headers such as Idempotency-Key on POST requests with credentials', () => {
    let responseBody: { orderGroupId: string } | undefined;

    client
      .post<{
        orderGroupId: string;
      }>(
        'api/v1/ordering/checkout',
        { paymentMethod: 'Card' },
        { headers: { 'Idempotency-Key': 'idem-key-123' } },
      )
      .subscribe((res) => {
        responseBody = res;
      });

    const req = httpTesting.expectOne('/bff/api/v1/ordering/checkout');
    expect(req.request.method).toBe('POST');
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.headers.get('Idempotency-Key')).toBe('idem-key-123');
    req.flush({ orderGroupId: 'og-1' });

    expect(responseBody).toEqual({ orderGroupId: 'og-1' });
  });

  it('forwards BffRequestOptions headers on PUT and DELETE requests with credentials', () => {
    client
      .put(
        'api/v1/ads/stores/s1/campaigns/c1/controls',
        { maxCpcMinorUnits: 200 },
        { headers: { 'Idempotency-Key': 'put-idem-1' } },
      )
      .subscribe();
    const putReq = httpTesting.expectOne(
      '/bff/api/v1/ads/stores/s1/campaigns/c1/controls',
    );
    expect(putReq.request.method).toBe('PUT');
    expect(putReq.request.withCredentials).toBe(true);
    expect(putReq.request.headers.get('Idempotency-Key')).toBe('put-idem-1');
    putReq.flush({});

    client
      .delete(
        'api/identity/sessions/sess-2',
        { reason: 'test' },
        { headers: { 'X-Correlation-Id': 'corr-del-1' } },
      )
      .subscribe();
    const delReq = httpTesting.expectOne('/bff/api/identity/sessions/sess-2');
    expect(delReq.request.method).toBe('DELETE');
    expect(delReq.request.withCredentials).toBe(true);
    expect(delReq.request.headers.get('X-Correlation-Id')).toBe('corr-del-1');
    delReq.flush(null, { status: 204, statusText: 'No Content' });
  });
});
