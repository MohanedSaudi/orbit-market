import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ImpersonationApiClient } from './impersonation-api.client';
import {
  ActiveImpersonationSession,
  extractProblemDetail,
  StartImpersonationRequest,
} from './impersonation.models';

@Injectable({ providedIn: 'root' })
export class ImpersonationStore {
  private readonly api = inject(ImpersonationApiClient);
  private readonly sessionState = signal<ActiveImpersonationSession | null>(
    null,
  );
  private readonly busyState = signal(false);
  private readonly errorState = signal<string | null>(null);
  private hydrated = false;

  readonly session = this.sessionState.asReadonly();
  readonly isActive = computed(() => this.sessionState() !== null);
  readonly busy = this.busyState.asReadonly();
  readonly error = this.errorState.asReadonly();

  hydrate(): void {
    if (this.hydrated) {
      return;
    }
    this.hydrated = true;
    this.api.getCurrentUser().subscribe({
      next: (user) => {
        if (
          user.isImpersonating &&
          user.impersonationId &&
          user.actorId &&
          user.subjectId
        ) {
          this.sessionState.set({
            impersonationId: user.impersonationId,
            actorId: user.actorId,
            subjectId: user.subjectId,
            subjectEmail: user.email,
            subjectDisplayName: user.name,
            reason: null,
            expiresAt: user.impersonationExpiresAt,
          });
        }
      },
      error: () => {
        // Unauthenticated or unreachable BFF leaves banner hidden silently.
      },
    });
  }

  async start(
    request: StartImpersonationRequest,
    fallbackError: string,
  ): Promise<boolean> {
    this.busyState.set(true);
    this.errorState.set(null);
    try {
      const res = await firstValueFrom(this.api.start(request));
      this.sessionState.set({
        impersonationId: res.impersonationId,
        actorId: res.actorId,
        subjectId: res.subjectId,
        subjectEmail: res.subjectEmail,
        subjectDisplayName: res.subjectDisplayName,
        reason: request.reason,
        expiresAt: res.expiresAt,
      });
      this.hydrated = true;
      return true;
    } catch (err: unknown) {
      this.errorState.set(extractProblemDetail(err, fallbackError));
      return false;
    } finally {
      this.busyState.set(false);
    }
  }

  async stop(fallbackError: string, endReason?: string): Promise<boolean> {
    this.busyState.set(true);
    this.errorState.set(null);
    try {
      await firstValueFrom(this.api.stop(endReason ? { endReason } : {}));
      this.sessionState.set(null);
      return true;
    } catch (err: unknown) {
      this.errorState.set(extractProblemDetail(err, fallbackError));
      return false;
    } finally {
      this.busyState.set(false);
    }
  }

  clearError(): void {
    this.errorState.set(null);
  }
}
