import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import {
  AuthService,
  AuthStore,
  ORBIT_AUTH_CONFIG,
  sanitizeLocalReturnUrl,
} from '@orbit-web/shared/auth';
import { map } from 'rxjs';

const VENDOR_ROLES = ['VendorOwner', 'VendorStaff', 'Admin'] as const;
const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const storeScopedVendorGuard: CanActivateFn = (route, state) => {
  const authService = inject(AuthService);
  const store = inject(AuthStore);
  const router = inject(Router);
  const config = inject(ORBIT_AUTH_CONFIG);

  return authService.loadUser().pipe(
    map(() => {
      if (!store.isAuthenticated()) {
        return router.createUrlTree([config.loginRoute], {
          queryParams: { returnUrl: sanitizeLocalReturnUrl(state.url) },
        });
      }

      if (!store.hasAnyRole(VENDOR_ROLES)) {
        return router.createUrlTree([config.unauthorizedRedirectRoute]);
      }

      const rawStoreId =
        route.params['storeId'] ?? route.queryParams['storeId'];
      if (
        typeof rawStoreId === 'string' &&
        rawStoreId.trim().length > 0 &&
        !UUID_PATTERN.test(rawStoreId.trim())
      ) {
        return router.createUrlTree([config.unauthorizedRedirectRoute]);
      }

      return true;
    }),
  );
};
