import { HttpErrorResponse } from '@angular/common/http';

export type PayoutBatchStatus =
  | 'Built'
  | 'Reviewed'
  | 'Approved'
  | 'Sending'
  | 'Completed'
  | 'PartiallyFailed'
  | 'Failed';

export type PayoutLineStatus = 'Pending' | 'Sent' | 'Failed';

export interface PayoutLineDto {
  readonly id: string;
  readonly vendorId: string;
  readonly bankAccountId: string;
  readonly maskedIban: string;
  readonly amountMinorUnits: number;
  readonly currencyCode: string;
  readonly lineIdempotencyKey: string;
  readonly status: PayoutLineStatus | string;
  readonly bankTransferReference: string | null;
  readonly ledgerJournalEntryId: string | null;
  readonly failureReason: string | null;
  readonly processedAt: string | null;
}

export interface PayoutBatchDto {
  readonly id: string;
  readonly idempotencyKey: string;
  readonly currencyCode: string;
  readonly totalAmountMinorUnits: number;
  readonly status: PayoutBatchStatus | string;
  readonly builtBy: string | null;
  readonly builtAt: string;
  readonly reviewedBy: string | null;
  readonly reviewedAt: string | null;
  readonly approvedBy: string | null;
  readonly approvedAt: string | null;
  readonly sendingStartedAt: string | null;
  readonly completedAt: string | null;
  readonly lines: readonly PayoutLineDto[];
}

export interface SendPayoutsResponse {
  readonly batch: PayoutBatchDto;
  readonly sentCount: number;
  readonly failedCount: number;
  readonly alreadyProcessed: boolean;
}

export const PAYOUT_UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function normalizeActorId(value: string | null | undefined): string {
  return value?.trim().toLowerCase() ?? '';
}

export function isSameActor(
  left: string | null | undefined,
  right: string | null | undefined,
): boolean {
  const a = normalizeActorId(left);
  const b = normalizeActorId(right);
  return a.length > 0 && a === b;
}

export function canApprovePayoutBatch(
  batch: PayoutBatchDto | null,
  currentUserSub: string | null | undefined,
): boolean {
  if (!batch || batch.status !== 'Reviewed') {
    return false;
  }
  const actor = normalizeActorId(currentUserSub);
  if (!actor) {
    return false;
  }
  if (isSameActor(actor, batch.reviewedBy)) {
    return false;
  }
  return !batch.builtBy || !isSameActor(actor, batch.builtBy);
}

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
    body?.['error'] === 'insufficient_user_authentication' ||
    (typeof body?.['type'] === 'string' &&
      body['type'].endsWith('/insufficient-user-authentication'))
  );
}
