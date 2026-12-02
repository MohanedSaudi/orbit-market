import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  GuardResult,
  provideRouter,
  Router,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import {
  BffUser,
  csrfAndStepUpInterceptor,
  provideOrbitAuth,
} from '@orbit-web/shared/auth';
import { firstValueFrom, isObservable } from 'rxjs';
import { storeScopedVendorGuard } from './store-scoped-vendor.guard';

const VENDOR_STAFF_USER: BffUser = {
  sub: 'kc-vendor-staff-1',
  email: 'staff@orbit.test',
  name: 'Omar Ali',
  sid: 'kc-sid-vendor-1',
  acr: '2',
  authTime: '1764520000',
  roles: ['VendorStaff'],
};

const BUYER_USER: BffUser = {
  sub: 'kc-buyer-1',
  email: 'buyer@orbit.test',
  name: 'Nadia Hassan',
  sid: 'kc-sid-buyer-1',
  acr: '1',
  authTime: '1764520000',
  roles: ['Buyer'],
};

function createRouteSnapshot(
  params: Record<string, string> = {},
  queryParams: Record<string, string> = {},
): ActivatedRouteSnapshot {
  return {
    params,
    queryParams,
  } as unknown as ActivatedRouteSnapshot;
}

describe('storeScopedVendorGuard', () => {
  let httpTesting: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        provideOrbitAuth(),
      ],
    });

    httpTesting = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  async function runGuard(
    route: ActivatedRouteSnapshot,
    url: string,
  ): Promise<GuardResult> {
    const state = { url } as RouterStateSnapshot;
    const result = TestBed.runInInjectionContext(() =>
      storeScopedVendorGuard(route, state),
    );
    if (isObservable(result)) {
      return await firstValueFrom(result);
    }
    return await Promise.resolve(result);
  }

  it('redirects unauthenticated users to login with sanitized returnUrl', async () => {
    const promise = runGuard(createRouteSnapshot(), '/inventory-pricing');
    httpTesting
      .expectOne('/bff/user')
      .flush('Unauthorized', { status: 401, statusText: 'Unauthorized' });

    const outcome = await promise;
    expect(outcome instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(outcome as UrlTree)).toBe(
      '/account/login?returnUrl=%2Finventory-pricing',
    );
  });

  it('redirects authenticated non-vendor users to unauthorized route', async () => {
    const promise = runGuard(createRouteSnapshot(), '/inventory-pricing');
    httpTesting.expectOne('/bff/user').flush(BUYER_USER);

    const outcome = await promise;
    expect(outcome instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(outcome as UrlTree)).toBe('/account');
  });

  it('allows authenticated VendorStaff without storeId param', async () => {
    const promise = runGuard(createRouteSnapshot(), '/inventory-pricing');
    httpTesting.expectOne('/bff/user').flush(VENDOR_STAFF_USER);

    const outcome = await promise;
    expect(outcome).toBe(true);
  });

  it('allows authenticated VendorStaff with valid UUID storeId queryParam', async () => {
    const storeId = '0195f1a2-3b4c-7d8e-9f0a-1b2c3d4e5f60';
    const promise = runGuard(
      createRouteSnapshot({}, { storeId }),
      `/inventory-pricing?storeId=${storeId}`,
    );
    httpTesting.expectOne('/bff/user').flush(VENDOR_STAFF_USER);

    const outcome = await promise;
    expect(outcome).toBe(true);
  });

  it('rejects authenticated VendorStaff when storeId param is not a valid UUID', async () => {
    const promise = runGuard(
      createRouteSnapshot({}, { storeId: 'not-a-uuid' }),
      '/inventory-pricing?storeId=not-a-uuid',
    );
    httpTesting.expectOne('/bff/user').flush(VENDOR_STAFF_USER);

    const outcome = await promise;
    expect(outcome instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(outcome as UrlTree)).toBe('/account');
  });
});
