import {
  HttpErrorResponse,
  HttpHeaders,
  provideHttpClient,
  withInterceptors,
} from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { BrowserNavigationService } from './browser-navigation.service';
import { csrfAndStepUpInterceptor } from './csrf-and-step-up.interceptor';

describe('CsrfAndStepUpInterceptorSpec', () => {
  let bffHttp: BffHttpClient;
  let httpTesting: HttpTestingController;
  let navigatedUrls: string[];
  let currentPath: string;

  beforeEach(() => {
    navigatedUrls = [];
    currentPath = '/account/payouts?tab=bank';

    const mockNavigation: Pick<
      BrowserNavigationService,
      'navigateExternal' | 'getCurrentRelativeUrl'
    > = {
      navigateExternal: (url: string) => {
        navigatedUrls.push(url);
      },
      getCurrentRelativeUrl: () => currentPath,
    };

    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        { provide: BrowserNavigationService, useValue: mockNavigation },
      ],
    });

    bffHttp = TestBed.inject(BffHttpClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('adds X-CSRF: 1 and X-Correlation-Id headers to /bff/ requests and preserves caller correlation id', () => {
    bffHttp.delete('api/identity/sessions/sess-42').subscribe();
    const req = httpTesting.expectOne('/bff/api/identity/sessions/sess-42');
    expect(req.request.headers.get('X-CSRF')).toBe('1');
    expect(req.request.headers.get('X-Correlation-Id')).toBeTruthy();
    expect(req.request.withCredentials).toBe(true);
    req.flush(null, { status: 204, statusText: 'No Content' });

    bffHttp
      .post(
        'api/identity/ping',
        {},
        { headers: { 'X-Correlation-Id': 'corr-custom-1' } },
      )
      .subscribe();
    const req2 = httpTesting.expectOne('/bff/api/identity/ping');
    expect(req2.request.headers.get('X-Correlation-Id')).toBe('corr-custom-1');
    req2.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('intercepts 401 with WWW-Authenticate insufficient_user_authentication and redirects to /bff/login', () => {
    let caughtError: HttpErrorResponse | undefined;

    bffHttp.post('api/payments/bank-account', { iban: 'EG123' }).subscribe({
      error: (err: HttpErrorResponse) => {
        caughtError = err;
      },
    });

    const req = httpTesting.expectOne('/bff/api/payments/bank-account');
    expect(req.request.headers.get('X-CSRF')).toBe('1');
    req.flush(
      { title: 'Step-up authentication required' },
      {
        status: 401,
        statusText: 'Unauthorized',
        headers: new HttpHeaders({
          'WWW-Authenticate':
            'Bearer error="insufficient_user_authentication", acr_values="2", max_age="300"',
        }),
      },
    );

    expect(caughtError?.status).toBe(401);
    expect(navigatedUrls).toEqual([
      '/bff/login?acr_values=2&max_age=300&returnUrl=%2Faccount%2Fpayouts%3Ftab%3Dbank',
    ]);
  });

  it('intercepts 401 with ProblemDetails JSON body insufficient_user_authentication and respects acr_values/max_age', () => {
    bffHttp.post('api/payments/payouts/approve', {}).subscribe({
      error: () => undefined,
    });

    const req = httpTesting.expectOne('/bff/api/payments/payouts/approve');
    req.flush(
      {
        type: 'https://orbit.market/problems/insufficient-user-authentication',
        status: 401,
        error: 'insufficient_user_authentication',
        acr_values: '2',
        max_age: '180',
      },
      { status: 401, statusText: 'Unauthorized' },
    );

    expect(navigatedUrls).toEqual([
      '/bff/login?acr_values=2&max_age=180&returnUrl=%2Faccount%2Fpayouts%3Ftab%3Dbank',
    ]);
  });

  it('defaults acr_values=2 and max_age=300 when omitted in insufficient_user_authentication response', () => {
    bffHttp.post('api/payments/bank-account', {}).subscribe({
      error: () => undefined,
    });

    const req = httpTesting.expectOne('/bff/api/payments/bank-account');
    req.flush(
      { error: 'insufficient_user_authentication' },
      { status: 401, statusText: 'Unauthorized' },
    );

    expect(navigatedUrls).toEqual([
      '/bff/login?acr_values=2&max_age=300&returnUrl=%2Faccount%2Fpayouts%3Ftab%3Dbank',
    ]);
  });

  it('does not redirect on plain 401 or 403 responses without insufficient_user_authentication', () => {
    bffHttp.get('user').subscribe({ error: () => undefined });
    const req1 = httpTesting.expectOne('/bff/user');
    req1.flush(null, { status: 401, statusText: 'Unauthorized' });

    bffHttp.post('api/admin/action', {}).subscribe({ error: () => undefined });
    const req2 = httpTesting.expectOne('/bff/api/admin/action');
    req2.flush(
      { title: 'Forbidden' },
      { status: 403, statusText: 'Forbidden' },
    );

    expect(navigatedUrls).toEqual([]);
  });
});
