import { HttpErrorResponse } from '@angular/common/http';

export interface StartImpersonationRequest {
  readonly targetUserId: string;
  readonly reason: string;
  readonly durationMinutes?: number;
}

export interface StartImpersonationResponse {
  readonly impersonationId: string;
  readonly actorId: string;
  readonly subjectUserId: string;
  readonly subjectId: string;
  readonly subjectEmail: string | null;
  readonly subjectDisplayName: string | null;
  readonly startedAt: string;
  readonly expiresAt: string;
}

export interface StopImpersonationRequest {
  readonly endReason?: string;
}

export interface BffUserImpersonationPayload {
  readonly sub: string;
  readonly email: string | null;
  readonly name: string | null;
  readonly isImpersonating: boolean;
  readonly actorId: string | null;
  readonly subjectId: string | null;
  readonly impersonationId: string | null;
  readonly impersonationExpiresAt: string | null;
}

export interface ActiveImpersonationSession {
  readonly impersonationId: string;
  readonly actorId: string;
  readonly subjectId: string;
  readonly subjectEmail: string | null;
  readonly subjectDisplayName: string | null;
  readonly reason: string | null;
  readonly expiresAt: string | null;
}

export function extractProblemDetail(err: unknown, fallback: string): string {
  if (
    err instanceof HttpErrorResponse &&
    err.error &&
    typeof err.error === 'object'
  ) {
    const body = err.error as { detail?: unknown; title?: unknown };
    if (typeof body.detail === 'string' && body.detail.trim().length > 0) {
      return body.detail;
    }
    if (typeof body.title === 'string' && body.title.trim().length > 0) {
      return body.title;
    }
  }
  return fallback;
}
