import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map } from 'rxjs';
import { ORBIT_AUTH_CONFIG, sanitizeLocalReturnUrl } from './auth.models';
import { AuthService } from './auth.service';
import { AuthStore } from './auth.store';

export const authGuard: CanActivateFn = (_route, state) => {
  const authService = inject(AuthService);
  const store = inject(AuthStore);
  const router = inject(Router);
  const config = inject(ORBIT_AUTH_CONFIG);

  return authService.loadUser().pipe(
    map(() => {
      if (store.isAuthenticated()) {
        return true;
      }

      return router.createUrlTree([config.loginRoute], {
        queryParams: { returnUrl: sanitizeLocalReturnUrl(state.url) },
      });
    }),
  );
};

export function roleGuard(requiredRoles: readonly string[]): CanActivateFn {
  return (_route, state) => {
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

        if (store.hasAnyRole(requiredRoles)) {
          return true;
        }

        return router.createUrlTree([config.unauthorizedRedirectRoute]);
      }),
    );
  };
}
