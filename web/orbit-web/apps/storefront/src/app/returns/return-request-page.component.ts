import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { finalize } from 'rxjs';
import { formatOrderMoney } from '../cart/cart.models';
import {
  BuyerOrderSummary,
  GetOrderTimelineResponse,
} from '../orders/orders.models';
import { translateOrderStatus } from '../orders/orders.translations';
import { StorefrontReturnsApiClient } from './returns.api';
import {
  extractReturnWindowClosed,
  formatDeadlineTimestamp,
  isReturnWindowClosed,
  isSafePhotoUrl,
  MAX_DETAILS_LENGTH,
  MAX_RETURN_PHOTOS,
  RETURN_REASONS,
  ReturnReason,
  ReturnRequestResponse,
  ReturnWindowClosedDetails,
} from './returns.models';
import {
  ReturnsTranslationKey,
  translateReturnReason,
  translateReturns,
} from './returns.translations';

@Component({
  selector: 'orbit-return-request-page',
  standalone: true,
  templateUrl: './return-request-page.component.html',
  styleUrl: './return-request-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReturnRequestPageComponent implements OnInit {
  private readonly api = inject(StorefrontReturnsApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;
  readonly reasons = RETURN_REASONS;
  readonly maxPhotos = MAX_RETURN_PHOTOS;
  readonly maxDetailsLength = MAX_DETAILS_LENGTH;

  readonly orders = signal<readonly BuyerOrderSummary[]>([]);
  readonly loadingOrders = signal<boolean>(false);
  readonly selectedSubOrderId = signal<string | null>(null);
  readonly timeline = signal<GetOrderTimelineResponse | null>(null);
  readonly loadingTimeline = signal<boolean>(false);

  readonly reason = signal<ReturnReason>('Defective');
  readonly details = signal<string>('');
  readonly photoUrlInput = signal<string>('');
  readonly photoUrls = signal<readonly string[]>([]);
  readonly photoError = signal<string | null>(null);

  readonly submitting = signal<boolean>(false);
  readonly errorMessage = signal<string | null>(null);
  readonly serverWindowClosed = signal<ReturnWindowClosedDetails | null>(null);
  readonly submittedReturn = signal<ReturnRequestResponse | null>(null);

  readonly selectedOrder = computed(
    () =>
      this.orders().find((o) => o.subOrderId === this.selectedSubOrderId()) ??
      null,
  );

  readonly activeStatus = computed(
    () =>
      this.timeline()?.currentStatus ?? this.selectedOrder()?.status ?? null,
  );

  readonly windowClosed = computed(
    () =>
      this.serverWindowClosed() !== null ||
      isReturnWindowClosed(
        this.activeStatus(),
        this.timeline()?.returnWindowClosesAt,
      ),
  );

  readonly canSubmitForm = computed(
    () =>
      this.selectedSubOrderId() !== null &&
      this.activeStatus() === 'Delivered' &&
      !this.windowClosed() &&
      this.submittedReturn() === null,
  );

  readonly deadlineClosedMessage = computed(() => {
    const serverClosed = this.serverWindowClosed();
    const closesAt =
      serverClosed?.closesAt ?? this.timeline()?.returnWindowClosesAt ?? null;
    const formatted = formatDeadlineTimestamp(closesAt, this.locale());
    if (serverClosed?.windowDays && formatted) {
      return this.t('returns.windowClosedWithDays')
        .replace('{days}', String(serverClosed.windowDays))
        .replace('{deadline}', formatted);
    }
    if (formatted) {
      return this.t('returns.windowClosedWithDate').replace(
        '{deadline}',
        formatted,
      );
    }
    return this.t('returns.windowClosedGeneric');
  });

  readonly openWindowLabel = computed(() => {
    const closesAt = this.timeline()?.returnWindowClosesAt;
    if (!closesAt || this.windowClosed()) {
      return null;
    }
    return formatDeadlineTimestamp(closesAt, this.locale());
  });

  ngOnInit(): void {
    const paramId = this.route.snapshot.paramMap.get('subOrderId')?.trim();
    const queryId = this.route.snapshot.queryParamMap.get('subOrderId')?.trim();
    const initialId = paramId || queryId || null;
    if (initialId) {
      this.selectedSubOrderId.set(initialId);
    }
    this.loadOrders();
  }

  t(key: ReturnsTranslationKey): string {
    return translateReturns(this.locale(), key);
  }

  reasonLabel(reason: string): string {
    return translateReturnReason(this.locale(), reason);
  }

  statusLabel(status: string): string {
    return translateOrderStatus(this.locale(), status);
  }

  formatMoney(minorUnits: number, currencyCode: string): string {
    return formatOrderMoney(minorUnits, currencyCode, this.locale()) ?? '';
  }

  selectOrder(subOrderId: string): void {
    this.selectedSubOrderId.set(subOrderId);
    this.errorMessage.set(null);
    this.photoError.set(null);
    this.serverWindowClosed.set(null);
    this.submittedReturn.set(null);
    this.loadTimeline(subOrderId);
  }

  onReasonChange(event: Event): void {
    this.reason.set((event.target as HTMLSelectElement).value as ReturnReason);
  }

  onDetailsInput(event: Event): void {
    this.details.set((event.target as HTMLTextAreaElement).value);
  }

  onPhotoUrlInput(event: Event): void {
    this.photoUrlInput.set((event.target as HTMLInputElement).value);
    this.photoError.set(null);
  }

  addPhoto(): void {
    const candidate = this.photoUrlInput().trim();
    if (this.photoUrls().length >= MAX_RETURN_PHOTOS) {
      this.photoError.set(this.t('returns.photoLimitReached'));
      return;
    }
    if (!isSafePhotoUrl(candidate)) {
      this.photoError.set(this.t('returns.photoInvalid'));
      return;
    }
    if (this.photoUrls().includes(candidate)) {
      this.photoError.set(this.t('returns.photoDuplicate'));
      return;
    }
    this.photoUrls.update((list) => [...list, candidate]);
    this.photoUrlInput.set('');
    this.photoError.set(null);
  }

  removePhoto(url: string): void {
    this.photoUrls.update((list) => list.filter((item) => item !== url));
    this.photoError.set(null);
  }

  submitReturn(): void {
    const subOrderId = this.selectedSubOrderId();
    if (!subOrderId || this.submitting() || this.windowClosed()) {
      return;
    }

    const trimmedDetails = this.details().trim();
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.serverWindowClosed.set(null);

    this.api
      .requestReturn(subOrderId, {
        reason: this.reason(),
        details: trimmedDetails.length > 0 ? trimmedDetails : null,
        photoUrls: this.photoUrls(),
      })
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (created) => {
          this.submittedReturn.set(created);
          this.details.set('');
          this.photoUrls.set([]);
        },
        error: (err: unknown) => {
          const closed = extractReturnWindowClosed(err);
          if (closed) {
            this.serverWindowClosed.set(closed);
            return;
          }
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('returns.errorFallback'),
          );
        },
      });
  }

  private loadOrders(): void {
    this.loadingOrders.set(true);
    this.errorMessage.set(null);

    this.api
      .listBuyerOrders()
      .pipe(
        finalize(() => this.loadingOrders.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (res) => {
          this.orders.set(res.orders);
          const current = this.selectedSubOrderId();
          const hasCurrent =
            current !== null &&
            res.orders.some((o) => o.subOrderId === current);
          const preferred =
            res.orders.find((o) => o.status === 'Delivered') ?? res.orders[0];
          const nextId = hasCurrent ? current : (preferred?.subOrderId ?? null);
          if (nextId) {
            this.selectOrder(nextId);
          }
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('returns.errorFallback'),
          );
        },
      });
  }

  private loadTimeline(subOrderId: string): void {
    this.loadingTimeline.set(true);
    this.timeline.set(null);

    this.api
      .getOrderTimeline(subOrderId)
      .pipe(
        finalize(() => this.loadingTimeline.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (tl) => this.timeline.set(tl),
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('returns.errorFallback'),
          );
        },
      });
  }
}
