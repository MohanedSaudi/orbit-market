import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { ORBIT_AUTH_CONFIG } from './auth.models';
import { AuthService } from './auth.service';
import { BrowserNavigationService } from './browser-navigation.service';

const INSUFFICIENT_AUTH_ERROR = 'insufficient_user_authentication';
const INSUFFICIENT_AUTH_PROBLEM_SUFFIX = '/insufficient-user-authentication';
const CSRF_HEADER_NAME = 'X-CSRF';
const CSRF_HEADER_VALUE = '1';
const CORRELATION_ID_HEADER_NAME = 'X-Correlation-Id';

function createCorrelationId(): string {
  if (
    typeof globalThis.crypto !== 'undefined' &&
    typeof globalThis.crypto.randomUUID === 'function'
  ) {
    return globalThis.crypto.randomUUID();
  }
  return `orbit-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

interface StepUpChallenge {
  readonly acrValues: string;
  readonly maxAge: string;
}

function parseWwwAuthenticateParam(
  header: string,
  paramName: string,
): string | null {
  const match = new RegExp(`${paramName}="([^"]+)"`, 'i').exec(header);
  return match?.[1]?.trim() || null;
}

function extractStepUpChallenge(
  error: HttpErrorResponse,
  defaultAcr: string,
  defaultMaxAge: string,
): StepUpChallenge | null {
  if (error.status !== 401) {
    return null;
  }

  const wwwAuth = error.headers?.get('WWW-Authenticate') ?? '';
  const hasHeaderChallenge =
    parseWwwAuthenticateParam(wwwAuth, 'error') === INSUFFICIENT_AUTH_ERROR;

  const body =
    error.error && typeof error.error === 'object'
      ? (error.error as Record<string, unknown>)
      : null;

  const hasBodyChallenge =
    body?.['error'] === INSUFFICIENT_AUTH_ERROR ||
    (typeof body?.['type'] === 'string' &&
      body['type'].endsWith(INSUFFICIENT_AUTH_PROBLEM_SUFFIX));

  if (!hasHeaderChallenge && !hasBodyChallenge) {
    return null;
  }

  const headerAcr = parseWwwAuthenticateParam(wwwAuth, 'acr_values');
  const headerMaxAge = parseWwwAuthenticateParam(wwwAuth, 'max_age');

  const bodyAcr =
    typeof body?.['acr_values'] === 'string' && body['acr_values'].trim()
      ? body['acr_values'].trim()
      : null;
  const bodyMaxAge =
    typeof body?.['max_age'] === 'string' && body['max_age'].trim()
      ? body['max_age'].trim()
      : typeof body?.['max_age'] === 'number'
        ? String(body['max_age'])
        : null;

  return {
    acrValues: headerAcr ?? bodyAcr ?? defaultAcr,
    maxAge: headerMaxAge ?? bodyMaxAge ?? defaultMaxAge,
  };
}

export const csrfAndStepUpInterceptor: HttpInterceptorFn = (req, next) => {
  const authService = inject(AuthService);
  const navigation = inject(BrowserNavigationService);
  const config = inject(ORBIT_AUTH_CONFIG);

  const isBffRequest = req.url === '/bff' || req.url.startsWith('/bff/');
  const headersToSet: Record<string, string> = {};
  if (isBffRequest && !req.headers.has(CSRF_HEADER_NAME)) {
    headersToSet[CSRF_HEADER_NAME] = CSRF_HEADER_VALUE;
  }
  if (isBffRequest && !req.headers.has(CORRELATION_ID_HEADER_NAME)) {
    headersToSet[CORRELATION_ID_HEADER_NAME] = createCorrelationId();
  }
  const outgoingRequest =
    Object.keys(headersToSet).length > 0
      ? req.clone({ setHeaders: headersToSet })
      : req;

  return next(outgoingRequest).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse) {
        const challenge = extractStepUpChallenge(
          error,
          config.defaultStepUpAcr,
          config.defaultStepUpMaxAge,
        );

        if (challenge) {
          const stepUpUrl = authService.buildStepUpLoginUrl({
            acrValues: challenge.acrValues,
            maxAge: challenge.maxAge,
            returnUrl: navigation.getCurrentRelativeUrl(),
          });
          navigation.navigateExternal(stepUpUrl);
        }
      }

      return throwError(() => error);
    }),
  );
};
