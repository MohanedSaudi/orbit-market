import { isPlatformBrowser } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  DOCUMENT,
  inject,
  OnInit,
  PLATFORM_ID,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import {
  extractProblemDetails,
  ProblemDetailsResponse,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { EMPTY, expand, Subscription, switchMap, take, timer } from 'rxjs';
import { formatOrderMoney } from '../cart/cart.models';
import { CartStore } from '../cart/cart.store';
import { CheckoutApiClient } from './checkout.api';
import {
  CHECKOUT_LAST_ORDER_GROUP_KEY,
  CHECKOUT_POLL_CONFIG,
  CheckoutStatusDto,
  CheckoutStep,
  isTerminalCheckoutStep,
} from './checkout.models';
import {
  CheckoutTranslationKey,
  translateCheckout,
} from './checkout.translations';

const STEP_TRANSLATION_MAP: Record<CheckoutStep, CheckoutTranslationKey> = {
  Started: 'return.stepStarted',
  Priced: 'return.stepPriced',
  StockReserved: 'return.stepStockReserved',
  PaymentInitiated: 'return.stepPaymentInitiated',
  Compensating: 'return.stepCompensating',
  Completed: 'return.stepCompleted',
  Rejected: 'return.stepRejected',
  Expired: 'return.stepExpired',
};

@Component({
  selector: 'orbit-checkout-return',
  imports: [RouterLink],
  templateUrl: './checkout-return.component.html',
  styleUrl: './checkout-return.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CheckoutReturnComponent implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly checkoutApi = inject(CheckoutApiClient);
  private readonly cartStore = inject(CartStore);
  private readonly pollConfig = inject(CHECKOUT_POLL_CONFIG);
  private readonly localeService = inject(LocaleService);
  private readonly document = inject(DOCUMENT);
  private readonly platformId = inject(PLATFORM_ID);
  private readonly destroyRef = inject(DestroyRef);

  private pollSubscription: Subscription | null = null;

  protected readonly orderGroupId = signal<string | null>(null);
  protected readonly status = signal<CheckoutStatusDto | null>(null);
  protected readonly polling = signal(false);
  protected readonly timedOut = signal(false);
  protected readonly problem = signal<ProblemDetailsResponse | null>(null);

  protected readonly isCompleted = computed(
    () => this.status()?.step === 'Completed',
  );
  protected readonly isFailed = computed(() => {
    const step = this.status()?.step;
    return step === 'Rejected' || step === 'Expired';
  });
  protected readonly formattedTotal = computed(() => {
    const current = this.status();
    if (!current) {
      return '';
    }

    return (
      formatOrderMoney(
        current.grandTotalMinorUnits,
        current.currencyCode,
        this.localeService.locale(),
      ) ?? ''
    );
  });

  ngOnInit(): void {
    const resolvedId = this.resolveOrderGroupId();
    this.orderGroupId.set(resolvedId);
    if (resolvedId) {
      this.startPolling(resolvedId);
    }

    this.destroyRef.onDestroy(() => this.pollSubscription?.unsubscribe());
  }

  protected t(key: CheckoutTranslationKey): string {
    return translateCheckout(this.localeService.locale(), key);
  }

  protected stepLabel(step: CheckoutStep): string {
    return this.t(STEP_TRANSLATION_MAP[step]);
  }

  protected refreshStatus(): void {
    const id = this.orderGroupId();
    if (id) {
      this.startPolling(id);
    }
  }

  private startPolling(orderGroupId: string): void {
    this.pollSubscription?.unsubscribe();
    this.polling.set(true);
    this.timedOut.set(false);
    this.problem.set(null);

    this.pollSubscription = this.checkoutApi
      .getCheckoutStatus(orderGroupId)
      .pipe(
        expand((dto) =>
          isTerminalCheckoutStep(dto.step)
            ? EMPTY
            : timer(this.pollConfig.intervalMs).pipe(
                switchMap(() =>
                  this.checkoutApi.getCheckoutStatus(orderGroupId),
                ),
              ),
        ),
        take(this.pollConfig.maxAttempts),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (dto) => {
          this.status.set(dto);
          if (isTerminalCheckoutStep(dto.step)) {
            this.polling.set(false);
            if (dto.step === 'Completed') {
              this.clearLastOrderGroupId();
              this.cartStore
                .loadCart()
                .pipe(takeUntilDestroyed(this.destroyRef))
                .subscribe({ error: () => undefined });
            }
          }
        },
        error: (error: unknown) => {
          this.polling.set(false);
          this.problem.set(extractProblemDetails(error));
        },
        complete: () => {
          const current = this.status();
          this.polling.set(false);
          if (!current || !isTerminalCheckoutStep(current.step)) {
            this.timedOut.set(true);
          }
        },
      });
  }

  private resolveOrderGroupId(): string | null {
    const paramId = this.route.snapshot.paramMap.get('orderGroupId')?.trim();
    if (paramId) {
      return paramId;
    }

    const queryId =
      this.route.snapshot.queryParamMap.get('orderGroupId')?.trim() ||
      this.route.snapshot.queryParamMap.get('order_group_id')?.trim();
    if (queryId) {
      return queryId;
    }

    if (!isPlatformBrowser(this.platformId)) {
      return null;
    }

    try {
      return (
        this.document.defaultView?.sessionStorage
          .getItem(CHECKOUT_LAST_ORDER_GROUP_KEY)
          ?.trim() || null
      );
    } catch {
      return null;
    }
  }

  private clearLastOrderGroupId(): void {
    if (!isPlatformBrowser(this.platformId)) {
      return;
    }

    try {
      this.document.defaultView?.sessionStorage.removeItem(
        CHECKOUT_LAST_ORDER_GROUP_KEY,
      );
    } catch {
      // Ignore storage cleanup errors.
    }
  }
}
