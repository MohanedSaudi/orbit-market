import { HttpErrorResponse } from '@angular/common/http';

export interface ProblemDetailsResponse {
  readonly type?: string;
  readonly title?: string;
  readonly status?: number;
  readonly detail?: string;
  readonly instance?: string;
  readonly code?: string;
  readonly traceId?: string;
  readonly errors?: Readonly<Record<string, readonly string[]>>;
}

export function extractProblemDetails(
  error: unknown,
): ProblemDetailsResponse | null {
  if (!(error instanceof HttpErrorResponse)) {
    return null;
  }

  const body = error.error;
  if (!body || typeof body !== 'object') {
    return null;
  }

  const record = body as Record<string, unknown>;
  const errors = normalizeErrors(record['errors']);

  return {
    type: typeof record['type'] === 'string' ? record['type'] : undefined,
    title: typeof record['title'] === 'string' ? record['title'] : undefined,
    status:
      typeof record['status'] === 'number' ? record['status'] : error.status,
    detail: typeof record['detail'] === 'string' ? record['detail'] : undefined,
    instance:
      typeof record['instance'] === 'string' ? record['instance'] : undefined,
    code: typeof record['code'] === 'string' ? record['code'] : undefined,
    traceId:
      typeof record['traceId'] === 'string' ? record['traceId'] : undefined,
    errors,
  };
}

function normalizeErrors(
  raw: unknown,
): Readonly<Record<string, readonly string[]>> | undefined {
  if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
    return undefined;
  }

  const entries: [string, readonly string[]][] = [];
  for (const [key, value] of Object.entries(raw as Record<string, unknown>)) {
    if (Array.isArray(value)) {
      const messages = value.filter(
        (item): item is string => typeof item === 'string' && item.length > 0,
      );
      if (messages.length > 0) {
        entries.push([key, messages]);
      }
    }
  }

  return entries.length > 0 ? Object.fromEntries(entries) : undefined;
}
