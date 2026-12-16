import { HttpErrorResponse } from '@angular/common/http';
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
import { RouterLink } from '@angular/router';
import { AuthService, AuthStore } from '@orbit-web/shared/auth';
import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { finalize } from 'rxjs';
import { PayoutBatchesApiClient } from './payout-batches-api.client';
import {
  canApprovePayoutBatch,
  isSameActor,
  isStepUpChallengeError,
  PAYOUT_UUID_PATTERN,
  PayoutBatchDto,
  SendPayoutsResponse,
} from './payout-batches.models';
import {
  PayoutBatchesTranslationKey,
  translatePayoutBatches,
} from './payout-batches.translations';

const THREE_DECIMAL_CURRENCIES = new Set(['KWD', 'BHD', 'OMR', 'JOD']);

@Component({
  selector: 'orbit-admin-payout-batches',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './payout-batches.component.html',
  styleUrl: './payout-batches.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PayoutBatchesComponent implements OnInit {
  private readonly api = inject(PayoutBatchesApiClient);
  private readonly authStore = inject(AuthStore);
  private readonly authService = inject(AuthService);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;
  readonly currentUser = this.authStore.user;
  readonly currentUserSub = computed(() => this.currentUser()?.sub ?? null);

  readonly batches = signal<readonly PayoutBatchDto[]>([]);
  readonly selectedBatchId = signal<string | null>(null);
  readonly batchIdInput = signal('');
  readonly loadingList = signal(false);
  readonly listUnavailable = signal(false);
  readonly submitting = signal(false);
  readonly stepUpRequired = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly dispatchResult = signal<SendPayoutsResponse | null>(null);

  readonly selectedBatch = computed<PayoutBatchDto | null>(() => {
    const id = this.selectedBatchId();
    return id ? (this.batches().find((b) => b.id === id) ?? null) : null;
  });

  readonly canReview = computed(() => {
    if (this.submitting()) {
      return false;
    }
    const batch = this.selectedBatch();
    if (batch) {
      return batch.status === 'Built';
    }
    return PAYOUT_UUID_PATTERN.test(this.batchIdInput().trim());
  });

  readonly canApprove = computed(
    () =>
      !this.submitting() &&
      canApprovePayoutBatch(this.selectedBatch(), this.currentUserSub()),
  );

  readonly isFourEyesBlocked = computed(() => {
    const batch = this.selectedBatch();
    return (
      batch !== null &&
      batch.status === 'Reviewed' &&
      !canApprovePayoutBatch(batch, this.currentUserSub())
    );
  });

  ngOnInit(): void {
    if (!this.authStore.isLoaded()) {
      this.authService
        .loadUser()
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe();
    }
    this.loadBatches();
  }

  t(key: PayoutBatchesTranslationKey): string {
    return translatePayoutBatches(this.locale(), key);
  }

  matchesCurrentUser(actorId: string | null | undefined): boolean {
    return isSameActor(this.currentUserSub(), actorId);
  }

  formatAmount(minorUnits: number, currencyCode: string): string {
    const decimals = THREE_DECIMAL_CURRENCIES.has(currencyCode.toUpperCase())
      ? 3
      : 2;
    const value = minorUnits / 10 ** decimals;
    return value.toLocaleString(this.locale() === 'ar-EG' ? 'ar-EG' : 'en-US', {
      minimumFractionDigits: decimals,
      maximumFractionDigits: decimals,
    });
  }

  onBatchIdInput(event: Event): void {
    this.batchIdInput.set((event.target as HTMLInputElement).value);
    this.errorMessage.set(null);
  }

  selectBatch(batch: PayoutBatchDto): void {
    this.selectedBatchId.set(batch.id);
    this.batchIdInput.set(batch.id);
    this.stepUpRequired.set(false);
    this.errorMessage.set(null);
    this.dispatchResult.set(null);
  }

  loadBatches(): void {
    this.loadingList.set(true);
    this.errorMessage.set(null);
    this.api
      .listBatches()
      .pipe(
        finalize(() => this.loadingList.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (items) => {
          this.listUnavailable.set(false);
          this.batches.set(items);
          if (items.length > 0 && !this.selectedBatch()) {
            this.selectBatch(items[0]);
          }
        },
        error: (err: unknown) => {
          if (
            err instanceof HttpErrorResponse &&
            (err.status === 404 || err.status === 405)
          ) {
            this.listUnavailable.set(true);
            return;
          }
          this.handleError(err);
        },
      });
  }

  loadBatchById(): void {
    const id = this.batchIdInput().trim();
    if (!PAYOUT_UUID_PATTERN.test(id)) {
      this.errorMessage.set(this.t('payouts.invalidBatchId'));
      return;
    }
    this.loadingList.set(true);
    this.errorMessage.set(null);
    this.api
      .getBatch(id)
      .pipe(
        finalize(() => this.loadingList.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (batch) => this.upsertAndSelect(batch),
        error: (err: unknown) => this.handleError(err),
      });
  }

  reviewBatch(): void {
    if (!this.canReview()) {
      return;
    }
    const batchId = this.selectedBatch()?.id ?? this.batchIdInput().trim();
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.stepUpRequired.set(false);

    this.api
      .reviewBatch(batchId)
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (updated) => this.upsertAndSelect(updated),
        error: (err: unknown) => this.handleError(err),
      });
  }

  approveBatch(): void {
    const batch = this.selectedBatch();
    if (!batch || !this.canApprove()) {
      return;
    }
    this.submitting.set(true);
    this.errorMessage.set(null);
    this.stepUpRequired.set(false);

    this.api
      .approveBatch(batch.id)
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => {
          this.dispatchResult.set(response);
          this.upsertAndSelect(response.batch);
        },
        error: (err: unknown) => {
          if (isStepUpChallengeError(err)) {
            this.stepUpRequired.set(true);
            return;
          }
          this.handleError(err);
        },
      });
  }

  triggerStepUp(): void {
    this.authService.login({ acrValues: '2', maxAge: 300 });
  }

  private upsertAndSelect(batch: PayoutBatchDto): void {
    const current = this.batches();
    const idx = current.findIndex((b) => b.id === batch.id);
    const next =
      idx === -1
        ? [batch, ...current]
        : current.map((b, i) => (i === idx ? batch : b));
    this.batches.set(next);
    this.selectedBatchId.set(batch.id);
    this.batchIdInput.set(batch.id);
  }

  private handleError(err: unknown): void {
    const problem = extractProblemDetails(err);
    this.errorMessage.set(
      problem?.detail ?? problem?.title ?? this.t('payouts.errorFallback'),
    );
  }
}
