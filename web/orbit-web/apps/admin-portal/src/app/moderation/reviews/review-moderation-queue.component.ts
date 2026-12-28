import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { AdminReviewModerationApiClient } from './review-moderation.api';
import { PendingReviewItem } from './review-moderation.models';
import {
  ReviewModerationTranslationKey,
  translateReviewModeration,
} from './review-moderation.translations';

@Component({
  selector: 'orbit-review-moderation-queue',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .mod-root {
      display: grid;
      gap: 1rem;
      padding-inline: 1rem;
      padding-block: 1rem;
      text-align: start;
    }
    .card {
      border: 1px solid #d1d5db;
      border-radius: 0.5rem;
      padding-inline: 1rem;
      padding-block: 1rem;
      display: grid;
      gap: 0.5rem;
    }
    .actions {
      display: flex;
      gap: 0.5rem;
      justify-content: flex-start;
    }
    .error {
      color: #b91c1c;
    }
    .success {
      color: #15803d;
    }
  `,
  template: `
    <section
      class="mod-root"
      [attr.dir]="isRtl() ? 'rtl' : 'ltr'"
      [attr.lang]="locale()"
    >
      <h2>{{ t('revMod.title') }}</h2>

      @if (errorMessage()) {
        <p class="error" role="alert">{{ errorMessage() }}</p>
      }
      @if (statusMessage()) {
        <p class="success" role="status">{{ statusMessage() }}</p>
      }

      @if (displayedReviews().length === 0) {
        <p>{{ t('revMod.empty') }}</p>
      } @else {
        @for (item of displayedReviews(); track item.reviewId) {
          <article class="card">
            <div>
              <strong>{{ item.authorDisplayName }}</strong> —
              {{ item.rating }}/5
            </div>
            @if (item.title) {
              <h3>{{ item.title }}</h3>
            }
            <p>{{ item.body }}</p>
            <label [attr.for]="'reason-' + item.reviewId">{{
              t('revMod.reason')
            }}</label>
            <input
              [id]="'reason-' + item.reviewId"
              type="text"
              [value]="reasonFor(item.reviewId)"
              (input)="onReasonInput(item.reviewId, $event)"
            />
            <div class="actions">
              <button
                type="button"
                [disabled]="busyId() === item.reviewId"
                (click)="approve(item.reviewId)"
              >
                {{ t('revMod.approve') }}
              </button>
              <button
                type="button"
                [disabled]="busyId() === item.reviewId"
                (click)="reject(item.reviewId)"
              >
                {{ t('revMod.reject') }}
              </button>
            </div>
          </article>
        }
      }

      <div class="card">
        <h3>{{ t('revMod.manualTitle') }}</h3>
        <label for="manual-review-id">{{ t('revMod.reviewId') }}</label>
        <input
          id="manual-review-id"
          type="text"
          [value]="manualReviewId()"
          (input)="manualReviewId.set(readValue($event))"
        />
        <label for="manual-reason">{{ t('revMod.reason') }}</label>
        <input
          id="manual-reason"
          type="text"
          [value]="reasonFor(manualReviewId())"
          (input)="onReasonInput(manualReviewId(), $event)"
        />
        <div class="actions">
          <button
            type="button"
            [disabled]="busyId() !== null"
            (click)="approve(manualReviewId())"
          >
            {{ t('revMod.approve') }}
          </button>
          <button
            type="button"
            [disabled]="busyId() !== null"
            (click)="reject(manualReviewId())"
          >
            {{ t('revMod.reject') }}
          </button>
        </div>
      </div>
    </section>
  `,
})
export class ReviewModerationQueueComponent implements OnInit {
  private readonly api = inject(AdminReviewModerationApiClient);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly reviews = input<readonly PendingReviewItem[]>([]);
  readonly loadedReviews = signal<readonly PendingReviewItem[]>([]);
  readonly displayedReviews = computed(() =>
    this.reviews().length > 0 ? this.reviews() : this.loadedReviews(),
  );
  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly manualReviewId = signal('');
  readonly reasons = signal<Readonly<Record<string, string>>>({});
  readonly busyId = signal<string | null>(null);
  readonly statusMessage = signal<string | null>(null);
  readonly errorMessage = signal<string | null>(null);

  ngOnInit(): void {
    if (this.reviews().length === 0) {
      this.loadPending();
    }
  }

  loadPending(page = 1): void {
    this.api
      .listPendingReviews(page, 20)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (res) => this.loadedReviews.set(res.items),
        error: (err: unknown) =>
          this.errorMessage.set(
            extractProblemDetails(err)?.detail ?? this.t('revMod.actionError'),
          ),
      });
  }

  t(key: ReviewModerationTranslationKey): string {
    return translateReviewModeration(this.locale(), key);
  }

  readValue(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  reasonFor(reviewId: string): string {
    return this.reasons()[reviewId.trim()] ?? '';
  }

  setReason(reviewId: string, value: string): void {
    const id = reviewId.trim();
    this.reasons.update((curr) => ({ ...curr, [id]: value }));
  }

  onReasonInput(reviewId: string, event: Event): void {
    this.setReason(reviewId, this.readValue(event));
  }

  approve(reviewId: string): void {
    this.moderate(reviewId, true, null);
  }

  reject(reviewId: string): void {
    const reason = this.reasonFor(reviewId).trim();
    if (!reason) {
      this.errorMessage.set(this.t('revMod.reasonRequired'));
      return;
    }
    this.moderate(reviewId, false, reason);
  }

  private moderate(
    rawId: string,
    approve: boolean,
    reason: string | null,
  ): void {
    const reviewId = rawId.trim();
    if (!reviewId) {
      this.errorMessage.set(this.t('revMod.reviewIdRequired'));
      return;
    }

    this.errorMessage.set(null);
    this.statusMessage.set(null);
    this.busyId.set(reviewId);

    this.api
      .moderateReview(reviewId, { approve, reason })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.busyId.set(null);
          this.loadedReviews.update((items) =>
            items.filter((item) => item.reviewId !== reviewId),
          );
          this.statusMessage.set(
            this.t(approve ? 'revMod.approvedOk' : 'revMod.rejectedOk'),
          );
        },
        error: (err: unknown) => {
          this.busyId.set(null);
          this.errorMessage.set(
            extractProblemDetails(err)?.detail ?? this.t('revMod.actionError'),
          );
        },
      });
  }
}
