import { InjectionToken, Provider } from '@angular/core';

export interface BffUser {
  readonly sub: string;
  readonly email: string | null;
  readonly name: string | null;
  readonly sid: string | null;
  readonly acr: string | null;
  readonly authTime: string | null;
  readonly roles: readonly string[];
}

export type AuthStatus =
  | 'unknown'
  | 'loading'
  | 'authenticated'
  | 'unauthenticated';

export interface OrbitAuthConfig {
  readonly bffLoginPath: string;
  readonly loginRoute: string;
  readonly unauthorizedRedirectRoute: string;
  readonly defaultStepUpAcr: string;
  readonly defaultStepUpMaxAge: string;
  readonly mfaEnrollmentUrl: string;
}

export const DEFAULT_MFA_ENROLLMENT_PATH =
  '/realms/orbit/account/#/security/signingin';

export function resolveMfaEnrollmentUrl(
  configuredUrl?: string | null,
  authOrigin?: string | null,
): string {
  const raw = configuredUrl?.trim() || DEFAULT_MFA_ENROLLMENT_PATH;
  if (raw.startsWith('https://')) {
    return raw;
  }
  const path = raw.startsWith('/') ? raw : DEFAULT_MFA_ENROLLMENT_PATH;
  const origin = authOrigin?.trim().replace(/\/+$/, '') ?? '';
  return origin.startsWith('https://') ? `${origin}${path}` : path;
}

export const DEFAULT_ORBIT_AUTH_CONFIG: OrbitAuthConfig = {
  bffLoginPath: '/bff/login',
  loginRoute: '/account/login',
  unauthorizedRedirectRoute: '/account',
  defaultStepUpAcr: '2',
  defaultStepUpMaxAge: '300',
  mfaEnrollmentUrl: DEFAULT_MFA_ENROLLMENT_PATH,
};

export const ORBIT_AUTH_CONFIG = new InjectionToken<OrbitAuthConfig>(
  'ORBIT_AUTH_CONFIG',
  {
    providedIn: 'root',
    factory: () => {
      const runtime = (
        globalThis as { __ORBIT_AUTH_CONFIG__?: Partial<OrbitAuthConfig> }
      ).__ORBIT_AUTH_CONFIG__;
      return {
        ...DEFAULT_ORBIT_AUTH_CONFIG,
        ...runtime,
        mfaEnrollmentUrl: resolveMfaEnrollmentUrl(runtime?.mfaEnrollmentUrl),
      };
    },
  },
);

export function provideOrbitAuth(
  overrides: Partial<OrbitAuthConfig> = {},
): Provider {
  return {
    provide: ORBIT_AUTH_CONFIG,
    useValue: {
      ...DEFAULT_ORBIT_AUTH_CONFIG,
      ...overrides,
    },
  };
}

export function sanitizeLocalReturnUrl(raw?: string | null): string {
  if (!raw) {
    return '/';
  }

  const trimmed = raw.trim();
  if (
    !trimmed.startsWith('/') ||
    trimmed.startsWith('//') ||
    trimmed.startsWith('/\\') ||
    trimmed.includes('\\')
  ) {
    return '/';
  }

  return trimmed;
}
