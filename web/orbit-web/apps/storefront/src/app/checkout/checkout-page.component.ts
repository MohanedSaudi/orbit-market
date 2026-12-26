import { isPlatformBrowser } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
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
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { BrowserNavigationService } from '@orbit-web/shared/auth';
import {
  extractProblemDetails,
  ProblemDetailsResponse,
} from '@orbit-web/shared/data-access';
import { LocaleService } from '@orbit-web/shared/i18n';
import { finalize } from 'rxjs';
import { formatOrderMoney } from '../cart/cart.models';
import { CartStore } from '../cart/cart.store';
import { CheckoutApiClient } from './checkout.api';
import { CheckoutPromoCodeComponent } from './checkout-promo-code.component';
import {
  CHECKOUT_LAST_ORDER_GROUP_KEY,
  createIdempotencyKey,
  EGYPT_GOVERNORATES,
  EgyptGovernorate,
  egyptianPhoneValidator,
  isSafePaymentRedirectUrl,
  normalizeEgyptianPhone,
  PaymentMethodOption,
  StartCheckoutRequest,
} from './checkout.models';
import {
  CheckoutTranslationKey,
  translateCheckout,
} from './checkout.translations';

function isPromoRefusalProblem(
  problem: ProblemDetailsResponse | null,
): boolean {
  if (!problem) {
    return false;
  }

  const code = (problem.code ?? '').trim();
  if (
    code.startsWith('Pricing.Coupon.') ||
    code.startsWith('Pricing.Promotion.') ||
    code.startsWith('Pricing.Campaign.') ||
    code.toLowerCase().includes('coupon') ||
    code.toLowerCase().includes('promo')
  ) {
    return true;
  }

  const type = (problem.type ?? '').toLowerCase();
  if (type.includes('coupon') || type.includes('promotion')) {
    return true;
  }

  if (problem.errors) {
    return Object.keys(problem.errors).some((key) =>
      key.toLowerCase().includes('coupon'),
    );
  }

  return false;
}

@Component({
  selector: 'orbit-checkout-page',
  imports: [ReactiveFormsModule, RouterLink, CheckoutPromoCodeComponent],
  templateUrl: './checkout-page.component.html',
  styleUrl: './checkout-page.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CheckoutPageComponent implements OnInit {
  private readonly fb = inject(FormBuilder);
  private readonly checkoutApi = inject(CheckoutApiClient);
  protected readonly cartStore = inject(CartStore);
  private readonly navigation = inject(BrowserNavigationService);
  private readonly router = inject(Router);
  private readonly localeService = inject(LocaleService);
  private readonly document = inject(DOCUMENT);
  private readonly platformId = inject(PLATFORM_ID);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly governorates = EGYPT_GOVERNORATES;
  protected readonly paymentMethods: readonly {
    readonly value: PaymentMethodOption;
    readonly labelKey: CheckoutTranslationKey;
  }[] = [
    { value: 'Card', labelKey: 'checkout.methodCard' },
    { value: 'Meeza', labelKey: 'checkout.methodMeeza' },
    { value: 'MobileWallet', labelKey: 'checkout.methodMobileWallet' },
  ];

  protected readonly form = this.fb.nonNullable.group({
    recipientName: ['', [Validators.required, Validators.maxLength(120)]],
    phone: [
      '',
      [Validators.required, Validators.maxLength(32), egyptianPhoneValidator],
    ],
    line1: ['', [Validators.required, Validators.maxLength(200)]],
    line2: ['', [Validators.maxLength(200)]],
    city: ['', [Validators.required, Validators.maxLength(100)]],
    governorateCode: ['CAI', [Validators.required, Validators.maxLength(16)]],
    postalCode: ['', [Validators.maxLength(20)]],
    paymentMethod: ['Card' as PaymentMethodOption, [Validators.required]],
    couponCode: ['', [Validators.maxLength(64)]],
  });

  protected readonly submitting = signal(false);
  protected readonly redirecting = signal(false);
  protected readonly inProgressConflict = signal(false);
  protected readonly problem = signal<ProblemDetailsResponse | null>(null);
  protected readonly appliedCouponCode = signal<string | null>(null);
  protected readonly promoRefusalProblem =
    signal<ProblemDetailsResponse | null>(null);
  private readonly idempotencyKey = signal(createIdempotencyKey());

  protected applyCouponCode(code: string): void {
    this.promoRefusalProblem.set(null);
    this.appliedCouponCode.set(code);
    this.form.controls.couponCode.setValue(code);
  }

  protected clearCouponCode(): void {
    this.promoRefusalProblem.set(null);
    this.appliedCouponCode.set(null);
    this.form.controls.couponCode.setValue('');
  }

  protected readonly formattedSubtotal = computed(
    () =>
      formatOrderMoney(
        this.cartStore.subtotalMinorUnits(),
        this.cartStore.currencyCode(),
        this.localeService.locale(),
      ) ?? '',
  );

  protected readonly problemErrors = computed<readonly string[]>(() => {
    const errors = this.problem()?.errors;
    return errors ? Object.values(errors).flat() : [];
  });

  ngOnInit(): void {
    this.cartStore
      .syncWithAuth()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ error: () => undefined });

    this.form.controls.couponCode.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        this.promoRefusalProblem.set(null);
      });

    this.form.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => {
        if (!this.submitting()) {
          this.idempotencyKey.set(createIdempotencyKey());
          this.inProgressConflict.set(false);
        }
      });
  }

  protected t(key: CheckoutTranslationKey): string {
    return translateCheckout(this.localeService.locale(), key);
  }

  protected governorateLabel(gov: EgyptGovernorate): string {
    return this.localeService.locale() === 'ar-EG' ? gov.ar : gov.en;
  }

  protected formatMoney(
    minorUnits: number | null,
    currencyCode: string | null | undefined,
  ): string {
    return (
      formatOrderMoney(
        minorUnits,
        currencyCode ?? this.cartStore.currencyCode(),
        this.localeService.locale(),
      ) ?? ''
    );
  }

  protected submit(): void {
    if (
      this.submitting() ||
      this.redirecting() ||
      this.cartStore.isEmpty() ||
      this.cartStore.hasUnavailablePrices()
    ) {
      return;
    }

    this.form.markAllAsTouched();
    if (this.form.invalid) {
      return;
    }

    const raw = this.form.getRawValue();
    const request: StartCheckoutRequest = {
      paymentMethod: raw.paymentMethod,
      shippingAddress: {
        recipientName: raw.recipientName.trim(),
        phone: normalizeEgyptianPhone(raw.phone),
        line1: raw.line1.trim(),
        line2: raw.line2.trim() || null,
        city: raw.city.trim(),
        governorateCode: raw.governorateCode.trim().toUpperCase(),
        postalCode: raw.postalCode.trim() || null,
        countryCode: 'EG',
      },
      couponCode: raw.couponCode.trim() || null,
    };

    this.submitting.set(true);
    this.problem.set(null);
    this.promoRefusalProblem.set(null);
    this.inProgressConflict.set(false);

    this.checkoutApi
      .startCheckout(request, this.idempotencyKey())
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => {
          this.storeLastOrderGroupId(response.orderGroupId);

          if (isSafePaymentRedirectUrl(response.redirectUrl)) {
            this.redirecting.set(true);
            this.navigation.navigateExternal(response.redirectUrl as string);
            return;
          }

          void this.router.navigate(['/checkout/return'], {
            queryParams: { orderGroupId: response.orderGroupId },
          });
        },
        error: (error: unknown) => {
          const extracted = extractProblemDetails(error);
          this.problem.set(extracted);
          this.promoRefusalProblem.set(
            isPromoRefusalProblem(extracted) ? extracted : null,
          );
          this.inProgressConflict.set(
            error instanceof HttpErrorResponse && error.status === 409,
          );
        },
      });
  }

  private storeLastOrderGroupId(orderGroupId: string): void {
    if (!isPlatformBrowser(this.platformId)) {
      return;
    }

    try {
      this.document.defaultView?.sessionStorage.setItem(
        CHECKOUT_LAST_ORDER_GROUP_KEY,
        orderGroupId,
      );
    } catch {
      // Ignore storage errors in private browsing modes.
    }
  }
}
