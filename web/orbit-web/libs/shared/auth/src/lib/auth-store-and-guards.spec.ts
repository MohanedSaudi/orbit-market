import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  provideRouter,
  Router,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import { firstValueFrom, isObservable } from 'rxjs';
import { authGuard, roleGuard } from './auth.guards';
import {
  BffUser,
  DEFAULT_ORBIT_AUTH_CONFIG,
  resolveMfaEnrollmentUrl,
} from './auth.models';
import { AuthService } from './auth.service';
import { AuthStore } from './auth.store';
import { BrowserNavigationService } from './browser-navigation.service';
import { csrfAndStepUpInterceptor } from './csrf-and-step-up.interceptor';

const BUYER_USER: BffUser = {
  sub: 'kc-sub-1',
  email: 'buyer@orbit.test',
  name: 'Nadia Hassan',
  sid: 'kc-sid-current',
  acr: '1',
  authTime: '1764520000',
  roles: ['Buyer'],
};

describe('AuthStoreAndGuardsSpec', () => {
  let store: AuthStore;
  let authService: AuthService;
  let httpTesting: HttpTestingController;
  let router: Router;
  let navigatedUrls: string[];

  beforeEach(() => {
    navigatedUrls = [];
    const mockNavigation: Pick<
      BrowserNavigationService,
      'navigateExternal' | 'getCurrentRelativeUrl'
    > = {
      navigateExternal: (url: string) => {
        navigatedUrls.push(url);
      },
      getCurrentRelativeUrl: () => '/account',
    };

    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([csrfAndStepUpInterceptor])),
        provideHttpClientTesting(),
        { provide: BrowserNavigationService, useValue: mockNavigation },
      ],
    });

    store = TestBed.inject(AuthStore);
    authService = TestBed.inject(AuthService);
    httpTesting = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('tracks user, roles, and authentication state in signals without touching browser storage', () => {
    const localSetSpy = vi.spyOn(Storage.prototype, 'setItem');

    expect(store.status()).toBe('unknown');
    expect(store.user()).toBeNull();
    expect(store.isAuthenticated()).toBe(false);
    expect(store.roles()).toEqual([]);

    store.setAuthenticated(BUYER_USER);

    expect(store.status()).toBe('authenticated');
    expect(store.user()).toEqual(BUYER_USER);
    expect(store.isAuthenticated()).toBe(true);
    expect(store.roles()).toEqual(['Buyer']);
    expect(store.hasRole('Buyer')).toBe(true);
    expect(store.hasRole('Admin')).toBe(false);
    expect(store.hasAnyRole(['VendorOwner', 'Buyer'])).toBe(true);

    store.setUnauthenticated();

    expect(store.status()).toBe('unauthenticated');
    expect(store.user()).toBeNull();
    expect(store.isAuthenticated()).toBe(false);
    expect(localSetSpy).not.toHaveBeenCalled();

    localSetSpy.mockRestore();
  });

  it('hydrates AuthStore from GET /bff/user and clears state on POST /bff/logout with X-CSRF: 1', async () => {
    const loadPromise = firstValueFrom(authService.loadUser());

    const userReq = httpTesting.expectOne('/bff/user');
    expect(userReq.request.method).toBe('GET');
    expect(userReq.request.withCredentials).toBe(true);
    userReq.flush(BUYER_USER);

    const loaded = await loadPromise;
    expect(loaded).toEqual(BUYER_USER);
    expect(store.isAuthenticated()).toBe(true);

    const logoutPromise = firstValueFrom(authService.logout());
    const logoutReq = httpTesting.expectOne('/bff/logout');
    expect(logoutReq.request.method).toBe('POST');
    expect(logoutReq.request.headers.get('X-CSRF')).toBe('1');
    logoutReq.flush(null, { status: 204, statusText: 'No Content' });

    await logoutPromise;
    expect(store.isAuthenticated()).toBe(false);
    expect(store.user()).toBeNull();
  });

  it('triggers /bff/login redirect with safe local returnUrl', () => {
    authService.login({ returnUrl: '/account/sessions' });
    authService.login({ returnUrl: 'https://evil.example/steal' });

    expect(navigatedUrls).toEqual([
      '/bff/login?returnUrl=%2Faccount%2Fsessions',
      '/bff/login?returnUrl=%2F',
    ]);
  });

  it('authGuard allows authenticated users and redirects unauthenticated users to /account/login', async () => {
    const route = {} as ActivatedRouteSnapshot;
    const state = { url: '/account/sessions' } as RouterStateSnapshot;

    const unauthResult = TestBed.runInInjectionContext(() =>
      authGuard(route, state),
    );
    const unauthPromise = isObservable(unauthResult)
      ? firstValueFrom(unauthResult)
      : Promise.resolve(unauthResult);

    httpTesting
      .expectOne('/bff/user')
      .flush(null, { status: 401, statusText: 'Unauthorized' });

    const tree = await unauthPromise;
    expect(tree instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(tree as UrlTree)).toBe(
      '/account/login?returnUrl=%2Faccount%2Fsessions',
    );

    store.setAuthenticated(BUYER_USER);
    const allowedResult = TestBed.runInInjectionContext(() =>
      authGuard(route, state),
    );
    const allowed = isObservable(allowedResult)
      ? await firstValueFrom(allowedResult)
      : await Promise.resolve(allowedResult);
    expect(allowed).toBe(true);
  });

  it('roleGuard allows matching roles and blocks authenticated users missing required roles', async () => {
    const route = {} as ActivatedRouteSnapshot;
    const state = { url: '/vendor/payouts' } as RouterStateSnapshot;

    store.setAuthenticated(BUYER_USER);

    const buyerGuard = roleGuard(['Buyer']);
    const buyerCheck = TestBed.runInInjectionContext(() =>
      buyerGuard(route, state),
    );
    const buyerAllowed = isObservable(buyerCheck)
      ? await firstValueFrom(buyerCheck)
      : await Promise.resolve(buyerCheck);
    expect(buyerAllowed).toBe(true);

    const vendorGuard = roleGuard(['VendorOwner', 'Admin']);
    const vendorCheck = TestBed.runInInjectionContext(() =>
      vendorGuard(route, state),
    );
    const vendorResult = isObservable(vendorCheck)
      ? await firstValueFrom(vendorCheck)
      : await Promise.resolve(vendorCheck);
    expect(vendorResult instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(vendorResult as UrlTree)).toBe('/account');
  });

  it('defaults mfaEnrollmentUrl to a relative path without localhost:8080 and resolves configured origins', () => {
    expect(DEFAULT_ORBIT_AUTH_CONFIG.mfaEnrollmentUrl).toBe(
      '/realms/orbit/account/#/security/signingin',
    );
    expect(DEFAULT_ORBIT_AUTH_CONFIG.mfaEnrollmentUrl).not.toContain(
      'localhost:8080',
    );
    expect(
      resolveMfaEnrollmentUrl(
        '/realms/orbit/account/#/security/signingin',
        'https://id.orbit.market/',
      ),
    ).toBe('https://id.orbit.market/realms/orbit/account/#/security/signingin');
    expect(
      resolveMfaEnrollmentUrl(
        'https://sso.orbit.market/realms/orbit/account/#/security/signingin',
      ),
    ).toBe(
      'https://sso.orbit.market/realms/orbit/account/#/security/signingin',
    );
  });
});
