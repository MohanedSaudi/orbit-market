import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { StorefrontReviewsApiClient } from './reviews.api';
import { ProductReviewItem, RatingSummaryResponse } from './reviews.models';
import {
  ReviewsTranslationKey,
  translateReviews,
} from './reviews.translations';

@Component({
  selector: 'orbit-product-reviews-page',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .reviews-root {
      display: grid;
      gap: 1.5rem;
      padding-inline: 1rem;
      padding-block: 1rem;
      text-align: start;
    }
    .card {
      border: 1px solid #d1d5db;
      border-radius: 0.5rem;
      padding-inline: 1rem;
      padding-block: 1rem;
    }
    .stars-row {
      display: flex;
      gap: 0.5rem;
      align-items: center;
      margin-block-end: 0.25rem;
    }
    .bar-track {
      flex: 1;
      height: 0.5rem;
      background: #e5e7eb;
      border-radius: 0.25rem;
      overflow: hidden;
    }
    .bar-fill {
      height: 100%;
      background: #f59e0b;
    }
    .field {
      display: grid;
      gap: 0.25rem;
      margin-block-end: 0.75rem;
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
      class="reviews-root"
      [attr.dir]="isRtl() ? 'rtl' : 'ltr'"
      [attr.lang]="locale()"
    >
      <h2>{{ t('reviews.title') }}</h2>

      @if (summary(); as s) {
        <div class="card" aria-live="polite">
          <h3>{{ t('reviews.summaryTitle') }}</h3>
          <p>
            <strong>{{ s.averageRating.toFixed(1) }}</strong> / 5 ({{
              s.reviewCount
            }}
            {{ t('reviews.totalReviews') }})
          </p>
          @for (row of distribution(); track row.stars) {
            <div class="stars-row">
              <span>{{ row.stars }}★</span>
              <div class="bar-track">
                <div class="bar-fill" [style.inline-size.%]="row.pct"></div>
              </div>
              <span>{{ row.count }}</span>
            </div>
          }
        </div>
      }

      @if (loading()) {
        <p>{{ t('reviews.loading') }}</p>
      } @else if (loadError()) {
        <p class="error" role="alert">{{ loadError() }}</p>
      } @else if (reviews().length === 0) {
        <p>{{ t('reviews.noReviews') }}</p>
      } @else {
        <ul class="card" style="list-style: none; padding-inline-start: 1rem;">
          @for (item of reviews(); track item.reviewId) {
            <li style="margin-block-end: 1rem;">
              <div>
                <strong>{{
                  item.isAnonymized
                    ? t('reviews.anonymous')
                    : item.authorDisplayName
                }}</strong>
                — {{ item.rating }}/5
              </div>
              @if (item.title) {
                <h4>{{ item.title }}</h4>
              }
              <p>{{ item.body }}</p>
            </li>
          }
        </ul>
        <div class="actions">
          <button
            type="button"
            [disabled]="page() <= 1"
            (click)="goToPage(page() - 1)"
          >
            {{ t('reviews.prevPage') }}
          </button>
          <button
            type="button"
            [disabled]="page() * pageSize >= totalCount()"
            (click)="goToPage(page() + 1)"
          >
            {{ t('reviews.nextPage') }}
          </button>
        </div>
      }

      <form class="card" (submit)="onSubmit($event)" novalidate>
        <h3>{{ t('reviews.formTitle') }}</h3>
        <div class="field">
          <label for="rev-order-line">{{ t('reviews.orderLineId') }}</label>
          <input
            id="rev-order-line"
            type="text"
            [value]="orderLineIdInput()"
            (input)="orderLineIdInput.set(readValue($event))"
          />
        </div>
        <div class="field">
          <label for="rev-rating">{{ t('reviews.rating') }}</label>
          <select
            id="rev-rating"
            [value]="rating()"
            (change)="onRatingChange($event)"
          >
            @for (n of [5, 4, 3, 2, 1]; track n) {
              <option [value]="n">{{ n }}</option>
            }
          </select>
        </div>
        <div class="field">
          <label for="rev-title">{{ t('reviews.titleField') }}</label>
          <input
            id="rev-title"
            type="text"
            [value]="titleInput()"
            (input)="titleInput.set(readValue($event))"
          />
        </div>
        <div class="field">
          <label for="rev-body">{{ t('reviews.bodyField') }}</label>
          <textarea
            id="rev-body"
            rows="3"
            [value]="bodyInput()"
            (input)="bodyInput.set(readValue($event))"
          ></textarea>
        </div>
        <div class="field">
          <label for="rev-author">{{ t('reviews.authorName') }}</label>
          <input
            id="rev-author"
            type="text"
            [value]="authorNameInput()"
            (input)="authorNameInput.set(readValue($event))"
          />
        </div>

        @if (formError()) {
          <p class="error" role="alert">{{ formError() }}</p>
        }
        @if (submitMessage()) {
          <p class="success" role="status">{{ submitMessage() }}</p>
        }

        <button type="submit" [disabled]="submitting()">
          {{ submitting() ? t('reviews.submitting') : t('reviews.submit') }}
        </button>
      </form>
    </section>
  `,
})
export class ProductReviewsPageComponent {
  private readonly api = inject(StorefrontReviewsApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);

  readonly productId = input<string>('');
  readonly orderLineId = input<string>('');
  readonly pageSize = 20;

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly summary = signal<RatingSummaryResponse | null>(null);
  readonly reviews = signal<readonly ProductReviewItem[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(1);
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);

  readonly orderLineIdInput = signal('');
  readonly rating = signal(5);
  readonly titleInput = signal('');
  readonly bodyInput = signal('');
  readonly authorNameInput = signal('');
  readonly submitting = signal(false);
  readonly formError = signal<string | null>(null);
  readonly submitMessage = signal<string | null>(null);

  readonly distribution = computed(() => {
    const s = this.summary();
    if (!s) return [];
    const total = s.reviewCount || 1;
    const rows = [
      { stars: 5, count: s.fiveStarCount },
      { stars: 4, count: s.fourStarCount },
      { stars: 3, count: s.threeStarCount },
      { stars: 2, count: s.twoStarCount },
      { stars: 1, count: s.oneStarCount },
    ];
    return rows.map((r) => ({ ...r, pct: (r.count / total) * 100 }));
  });

  private readonly routeParamMap = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });

  readonly activeProductId = computed(() => {
    return (
      this.productId().trim() ||
      this.routeParamMap()?.get('productId')?.trim() ||
      ''
    );
  });

  constructor() {
    effect(() => {
      const prefillOrderLine = this.orderLineId().trim();
      if (prefillOrderLine) {
        this.orderLineIdInput.set(prefillOrderLine);
      }
      const id = this.activeProductId();
      if (id) {
        this.loadProductReviews(id, 1);
      }
    });
  }

  t(key: ReviewsTranslationKey): string {
    return translateReviews(this.locale(), key);
  }

  readValue(event: Event): string {
    return (event.target as HTMLInputElement | HTMLTextAreaElement).value;
  }

  onRatingChange(event: Event): void {
    this.rating.set(Number((event.target as HTMLSelectElement).value));
  }

  goToPage(nextPage: number): void {
    const id = this.activeProductId();
    if (id && nextPage >= 1) {
      this.loadProductReviews(id, nextPage);
    }
  }

  loadProductReviews(productId: string, page: number): void {
    this.page.set(page);
    this.loading.set(true);
    this.loadError.set(null);

    this.api.getRatingSummary(productId).subscribe({
      next: (s) => this.summary.set(s),
      error: (err: unknown) =>
        this.loadError.set(
          extractProblemDetails(err)?.detail ?? this.t('reviews.loadError'),
        ),
    });

    this.api.listProductReviews(productId, page, this.pageSize).subscribe({
      next: (res) => {
        this.reviews.set(res.items);
        this.totalCount.set(res.totalCount);
        this.loading.set(false);
      },
      error: (err: unknown) => {
        this.loadError.set(
          extractProblemDetails(err)?.detail ?? this.t('reviews.loadError'),
        );
        this.loading.set(false);
      },
    });
  }

  onSubmit(event: Event): void {
    event.preventDefault();
    this.submitReview();
  }

  submitReview(): void {
    this.formError.set(null);
    this.submitMessage.set(null);

    const orderLineId = this.orderLineIdInput().trim();
    const rating = this.rating();
    const body = this.bodyInput().trim();

    if (!orderLineId) {
      this.formError.set(this.t('reviews.validationOrderLine'));
      return;
    }
    if (rating < 1 || rating > 5) {
      this.formError.set(this.t('reviews.validationRating'));
      return;
    }
    if (!body) {
      this.formError.set(this.t('reviews.validationBody'));
      return;
    }

    this.submitting.set(true);
    this.api
      .createReview({
        orderLineId,
        rating,
        title: this.titleInput().trim() || null,
        body,
        authorDisplayName: this.authorNameInput().trim() || null,
      })
      .subscribe({
        next: () => {
          this.submitting.set(false);
          this.submitMessage.set(this.t('reviews.submitSuccess'));
          this.titleInput.set('');
          this.bodyInput.set('');
        },
        error: (err: unknown) => {
          this.submitting.set(false);
          this.formError.set(
            extractProblemDetails(err)?.detail ?? this.t('reviews.submitError'),
          );
        },
      });
  }
}
