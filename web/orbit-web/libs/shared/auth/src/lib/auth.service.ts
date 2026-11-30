import { inject, Injectable } from '@angular/core';
import { BffHttpClient } from '@orbit-web/shared/data-access';
import { catchError, finalize, Observable, of, shareReplay, tap } from 'rxjs';
import {
  BffUser,
  ORBIT_AUTH_CONFIG,
  sanitizeLocalReturnUrl,
} from './auth.models';
import { AuthStore } from './auth.store';
import { BrowserNavigationService } from './browser-navigation.service';

export interface LoginOptions {
  readonly returnUrl?: string;
  readonly acrValues?: string;
  readonly maxAge?: string | number;
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly bffHttp = inject(BffHttpClient);
  private readonly store = inject(AuthStore);
  private readonly navigation = inject(BrowserNavigationService);
  private readonly config = inject(ORBIT_AUTH_CONFIG);

  private pendingLoad$: Observable<BffUser | null> | null = null;

  loadUser(force = false): Observable<BffUser | null> {
    if (!force && this.store.isLoaded()) {
      return of(this.store.user());
    }

    if (!force && this.pendingLoad$) {
      return this.pendingLoad$;
    }

    this.store.setLoading();

    const request$ = this.bffHttp.get<BffUser>('user').pipe(
      tap((user) => this.store.setAuthenticated(user)),
      catchError(() => {
        this.store.setUnauthenticated();
        return of(null);
      }),
      finalize(() => {
        this.pendingLoad$ = null;
      }),
      shareReplay(1),
    );

    this.pendingLoad$ = request$;
    return request$;
  }

  buildLoginUrl(options: LoginOptions = {}): string {
    const params = new URLSearchParams();

    if (options.acrValues) {
      params.set('acr_values', options.acrValues);
    }

    if (options.maxAge !== undefined && options.maxAge !== null) {
      params.set('max_age', String(options.maxAge));
    }

    const safeReturnUrl = sanitizeLocalReturnUrl(
      options.returnUrl ?? this.navigation.getCurrentRelativeUrl(),
    );
    params.set('returnUrl', safeReturnUrl);

    return `${this.config.bffLoginPath}?${params.toString()}`;
  }

  buildStepUpLoginUrl(options: LoginOptions = {}): string {
    return this.buildLoginUrl({
      acrValues: options.acrValues ?? this.config.defaultStepUpAcr,
      maxAge: options.maxAge ?? this.config.defaultStepUpMaxAge,
      returnUrl: options.returnUrl,
    });
  }

  login(options: LoginOptions = {}): void {
    this.navigation.navigateExternal(this.buildLoginUrl(options));
  }

  logout(): Observable<void> {
    return this.bffHttp.post<void>('logout', {}).pipe(
      tap(() => {
        this.store.setUnauthenticated();
      }),
    );
  }
}
