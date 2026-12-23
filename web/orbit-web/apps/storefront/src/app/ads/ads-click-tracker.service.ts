import { inject, Injectable, signal } from '@angular/core';
import { catchError, EMPTY, take } from 'rxjs';
import { StorefrontAdsApiClient } from './ads.api';
import { isTokenExpired } from './ads.models';

@Injectable({ providedIn: 'root' })
export class AdsClickTrackerService {
  private readonly api = inject(StorefrontAdsApiClient);
  private readonly seenTokens = new Set<string>();

  readonly trackedCount = signal(0);
  readonly lastError = signal<string | null>(null);

  trackClick(clickToken: string, tokenExpiresAt: string): void {
    const normalized = clickToken.trim();
    if (!normalized || isTokenExpired(tokenExpiresAt)) {
      return;
    }

    if (this.seenTokens.has(normalized)) {
      return;
    }

    this.seenTokens.add(normalized);
    this.lastError.set(null);

    this.api
      .recordClick(normalized)
      .pipe(
        take(1),
        catchError(() => {
          this.lastError.set('click_tracking_failed');
          return EMPTY;
        }),
      )
      .subscribe(() => {
        this.trackedCount.update((count) => count + 1);
      });
  }
}
