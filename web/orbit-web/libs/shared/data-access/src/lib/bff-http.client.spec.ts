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
});
