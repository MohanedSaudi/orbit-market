import { HttpErrorResponse } from '@angular/common/http';
import { SupportedLocale } from '@orbit-web/shared/i18n';

export type ReturnReason =
  | 'Defective'
  | 'DamagedInTransit'
  | 'WrongItem'
  | 'NotAsDescribed'
  | 'ChangedMind'
  | 'Other';

export const RETURN_REASONS: readonly ReturnReason[] = [
  'Defective',
  'DamagedInTransit',
  'WrongItem',
  'NotAsDescribed',
  'ChangedMind',
  'Other',
];

export const MAX_RETURN_PHOTOS = 5;
export const MAX_PHOTO_URL_LENGTH = 500;
export const MAX_DETAILS_LENGTH = 1000;
export const RETURN_WINDOW_CLOSED_CODE = 'Return.ReturnWindowClosed';

export interface RequestReturnRequest {
  readonly reason: ReturnReason;
  readonly details: string | null;
  readonly photoUrls: readonly string[];
}

export interface ReturnRequestResponse {
  readonly returnRequestId: string;
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly buyerId: string;
  readonly storeId: string;
  readonly status: string;
  readonly reason: string;
  readonly details: string | null;
  readonly photoUrls: readonly string[];
  readonly maxRefundableMinorUnits: number;
  readonly refundMinorUnits: number | null;
  readonly currencyCode: string;
  readonly requestedAt: string;
  readonly approvedAt: string | null;
  readonly rejectedAt: string | null;
  readonly rejectionReason: string | null;
  readonly completedAt: string | null;
  readonly resolutionNote: string | null;
}

export interface ReturnWindowClosedDetails {
  readonly windowDays: number | null;
  readonly closesAt: string | null;
}

export function isSafePhotoUrl(raw: string | null | undefined): boolean {
  if (!raw) {
    return false;
  }
  const trimmed = raw.trim();
  if (trimmed.length === 0 || trimmed.length > MAX_PHOTO_URL_LENGTH) {
    return false;
  }
  if (trimmed.startsWith('/') && !trimmed.startsWith('//')) {
    return true;
  }
  try {
    const parsed = new URL(trimmed);
    return parsed.protocol === 'https:' || parsed.protocol === 'http:';
  } catch {
    return false;
  }
}

export function isReturnWindowClosed(
  status: string | null | undefined,
  returnWindowClosesAt: string | null | undefined,
  nowMs = Date.now(),
): boolean {
  if (status === 'Completed') {
    return true;
  }
  if (!returnWindowClosesAt) {
    return false;
  }
  const parsed = Date.parse(returnWindowClosesAt);
  return !Number.isNaN(parsed) && nowMs > parsed;
}

export function extractReturnWindowClosed(
  error: unknown,
): ReturnWindowClosedDetails | null {
  if (!(error instanceof HttpErrorResponse)) {
    return null;
  }
  const body = error.error;
  if (!body || typeof body !== 'object') {
    return null;
  }
  const record = body as Record<string, unknown>;
  if (record['code'] !== RETURN_WINDOW_CLOSED_CODE) {
    return null;
  }
  const windowDays =
    typeof record['returnWindowDays'] === 'number'
      ? record['returnWindowDays']
      : null;
  const closesAt =
    typeof record['returnWindowClosesAt'] === 'string'
      ? record['returnWindowClosesAt']
      : null;
  return { windowDays, closesAt };
}

export function formatDeadlineTimestamp(
  iso: string | null | undefined,
  locale: SupportedLocale,
): string {
  if (!iso) {
    return '';
  }
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) {
    return iso;
  }
  return new Intl.DateTimeFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    dateStyle: 'medium',
    timeStyle: 'short',
  }).format(parsed);
}
