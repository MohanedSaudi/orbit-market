import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import {
  CouponDiscountKind,
  CouponDto,
  CreateCouponRequest,
  PricingService,
} from '@orbit-web/shared/data-access';
import { LocaleService, PricingTranslationKey } from '@orbit-web/shared/i18n';
import {
  formatMinorUnitsToEgp,
  mapPricingProblemDetails,
  parseEgpToMinorUnits,
  toIsoUtc,
} from './promotions.utils';

export interface CouponPreview {
  readonly originalMinorUnits: number;
  readonly discountMinorUnits: number;
  readonly finalMinorUnits: number;
  readonly minBasketNotMet: boolean;
}

@Component({
  selector: 'orbit-coupon-builder',
  standalone: true,
  templateUrl: './coupon-builder.component.html',
  styleUrl: './coupon-builder.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CouponBuilderComponent {
  private readonly pricingService = inject(PricingService);
  private readonly localeService = inject(LocaleService);

  readonly storeId = input.required<string>();
  readonly created = output<CouponDto>();

  readonly isRtl = this.localeService.isRtl;

  readonly code = signal('');
  readonly discountKind = signal<CouponDiscountKind>('Percentage');
  readonly percentage = signal('20');
  readonly fixedAmountEgp = signal('50.00');
  readonly maxDiscountEgp = signal('200.00');
  readonly minBasketEgp = signal('500.00');
  readonly globalCap = signal('1000');
  readonly perUserLimit = signal('1');
  readonly startsAt = signal('2026-06-01T00:00');
  readonly endsAt = signal('2026-06-30T23:59');
  readonly isStackable = signal(true);
  readonly allowFlashSaleItems = signal(false);

  // Live preview input
  readonly previewBasketEgp = signal('1000.00');

  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);
  readonly status = signal<string | null>(null);

  readonly previewResult = computed<CouponPreview>(() => {
    const basketMinor = parseEgpToMinorUnits(this.previewBasketEgp());
    if (basketMinor === null || Number.isNaN(basketMinor) || basketMinor <= 0) {
      return {
        originalMinorUnits: 0,
        discountMinorUnits: 0,
        finalMinorUnits: 0,
        minBasketNotMet: false,
      };
    }

    const minBasketMinor = parseEgpToMinorUnits(this.minBasketEgp());
    if (
      minBasketMinor !== null &&
      !Number.isNaN(minBasketMinor) &&
      basketMinor < minBasketMinor
    ) {
      return {
        originalMinorUnits: basketMinor,
        discountMinorUnits: 0,
        finalMinorUnits: basketMinor,
        minBasketNotMet: true,
      };
    }

    let discountMinor = 0;
    if (this.discountKind() === 'Percentage') {
      const pct = Math.max(0, Math.min(100, Number(this.percentage()) || 0));
      discountMinor = Math.round((basketMinor * pct) / 100);
      const maxCapMinor = parseEgpToMinorUnits(this.maxDiscountEgp());
      if (
        maxCapMinor !== null &&
        !Number.isNaN(maxCapMinor) &&
        maxCapMinor > 0
      ) {
        discountMinor = Math.min(discountMinor, maxCapMinor);
      }
    } else {
      const fixedMinor = parseEgpToMinorUnits(this.fixedAmountEgp());
      discountMinor =
        fixedMinor !== null && !Number.isNaN(fixedMinor)
          ? Math.min(basketMinor, fixedMinor)
          : 0;
    }

    return {
      originalMinorUnits: basketMinor,
      discountMinorUnits: discountMinor,
      finalMinorUnits: Math.max(0, basketMinor - discountMinor),
      minBasketNotMet: false,
    };
  });

  t(key: PricingTranslationKey): string {
    return this.localeService.translate(key);
  }

  formatEgp(minorUnits: number): string {
    return formatMinorUnitsToEgp(minorUnits);
  }

  submit(): void {
    this.error.set(null);
    this.status.set(null);

    const storeId = this.storeId().trim();
    if (!storeId) {
      this.error.set(this.t('promotions.validationStoreIdRequired'));
      return;
    }

    const code = this.code().trim().toUpperCase();
    if (!code) {
      this.error.set(this.t('promotions.validationCodeRequired'));
      return;
    }

    const startsAtIso = toIsoUtc(this.startsAt());
    const endsAtIso = toIsoUtc(this.endsAt());
    if (!startsAtIso || !endsAtIso || startsAtIso >= endsAtIso) {
      this.error.set(this.t('promotions.validationDateWindowInvalid'));
      return;
    }

    const kind = this.discountKind();
    const pct = Number(this.percentage());
    if (
      kind === 'Percentage' &&
      (!Number.isFinite(pct) || pct <= 0 || pct > 100)
    ) {
      this.error.set(this.t('promotions.validationPercentageInvalid'));
      return;
    }

    const fixedMinor = parseEgpToMinorUnits(this.fixedAmountEgp());
    if (
      kind === 'FixedAmount' &&
      (fixedMinor === null || Number.isNaN(fixedMinor) || fixedMinor <= 0)
    ) {
      this.error.set(this.t('promotions.validationAmountInvalid'));
      return;
    }

    const maxDiscountMinor = parseEgpToMinorUnits(this.maxDiscountEgp());
    const minBasketMinor = parseEgpToMinorUnits(this.minBasketEgp());
    if (
      (maxDiscountMinor !== null && Number.isNaN(maxDiscountMinor)) ||
      (minBasketMinor !== null && Number.isNaN(minBasketMinor))
    ) {
      this.error.set(this.t('promotions.validationAmountInvalid'));
      return;
    }

    const globalCapRaw = this.globalCap().trim();
    const parsedGlobalCap = globalCapRaw
      ? Math.floor(Number(globalCapRaw))
      : null;
    const perUser = Math.max(1, Math.floor(Number(this.perUserLimit()) || 1));

    const request: CreateCouponRequest = {
      storeId,
      code,
      discountKind: kind,
      percentage: kind === 'Percentage' ? pct : 0,
      fixedAmountMinorUnits: kind === 'FixedAmount' ? fixedMinor : null,
      maxDiscountMinorUnits: kind === 'Percentage' ? maxDiscountMinor : null,
      minimumBasketMinorUnits: minBasketMinor,
      currencyCode: 'EGP',
      globalCap: parsedGlobalCap,
      perUserLimit: perUser,
      startsAt: startsAtIso,
      endsAt: endsAtIso,
      isStackable: this.isStackable(),
      allowFlashSaleItems: this.allowFlashSaleItems(),
    };

    this.submitting.set(true);
    this.pricingService.createCoupon(request).subscribe({
      next: (coupon) => {
        this.submitting.set(false);
        this.status.set(this.t('promotions.couponCreated'));
        this.created.emit(coupon);
      },
      error: (err: unknown) => {
        this.submitting.set(false);
        this.error.set(mapPricingProblemDetails(err, (k) => this.t(k)));
      },
    });
  }
}
