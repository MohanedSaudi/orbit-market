import { HttpErrorResponse } from '@angular/common/http';

export interface ChangeBankDetailsRequest {
  readonly accountHolderName: string;
  readonly bankName: string;
  readonly iban: string;
  readonly swiftBic: string | null;
  readonly currencyCode: string;
}

export interface ChangeBankDetailsResponse {
  readonly bankAccountId: string;
  readonly vendorId: string;
  readonly accountHolderName: string;
  readonly bankName: string;
  readonly maskedIban: string;
  readonly swiftBic: string | null;
  readonly currencyCode: string;
  readonly coolingOffUntil: string;
  readonly isInCoolingOff: boolean;
  readonly updatedAt: string;
}

const INSUFFICIENT_AUTH_ERROR = 'insufficient_user_authentication';
const INSUFFICIENT_AUTH_PROBLEM_SUFFIX = '/insufficient-user-authentication';

export function isStepUpChallengeError(error: unknown): boolean {
  if (!(error instanceof HttpErrorResponse) || error.status !== 401) {
    return false;
  }

  const wwwAuth = error.headers?.get('WWW-Authenticate') ?? '';
  if (/error="insufficient_user_authentication"/i.test(wwwAuth)) {
    return true;
  }

  const body =
    error.error && typeof error.error === 'object'
      ? (error.error as Record<string, unknown>)
      : null;

  return (
    body?.['error'] === INSUFFICIENT_AUTH_ERROR ||
    (typeof body?.['type'] === 'string' &&
      body['type'].endsWith(INSUFFICIENT_AUTH_PROBLEM_SUFFIX))
  );
}
