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
  CreatePromotionRequest,
  PricingService,
  PromotionDiscountKind,
  PromotionDto,
  PromotionStackingGroup,
  PromotionStage,
} from '@orbit-web/shared/data-access';
import { LocaleService, PricingTranslationKey } from '@orbit-web/shared/i18n';
import {
  formatMinorUnitsToEgp,
  mapPricingProblemDetails,
  parseEgpToMinorUnits,
  parseSkuIds,
  toIsoUtc,
} from './promotions.utils';

export interface PromotionPreview {
  readonly originalMinorUnits: number;
  readonly discountMinorUnits: number;
  readonly finalMinorUnits: number;
}

@Component({
  selector: 'orbit-promotions-builder',
  standalone: true,
  templateUrl: './promotions-builder.component.html',
  styleUrl: './promotions-builder.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PromotionsBuilderComponent {
  private readonly pricingService = inject(PricingService);
  private readonly localeService = inject(LocaleService);

  readonly storeId = input.required<string>();
  readonly created = output<PromotionDto>();

  readonly isRtl = this.localeService.isRtl;

  readonly name = signal('');
  readonly discountKind = signal<PromotionDiscountKind>('Percentage');
  readonly stage = signal<PromotionStage>('Item');
  readonly stackingGroup = signal<PromotionStackingGroup>('Exclusive');
  readonly priority = signal('10');
  readonly percentage = signal('20');
  readonly amountEgp = signal('50.00');
  readonly buyQuantity = signal('1');
  readonly getQuantity = signal('1');
  readonly budgetCapEgp = signal('1000.00');
  readonly startsAt = signal('2026-06-01T00:00');
  readonly endsAt = signal('2026-06-30T23:59');
  readonly targetSkusText = signal('');
  readonly allowsCouponStacking = signal(false);

  // Live preview inputs
  readonly previewUnitPriceEgp = signal('500.00');
  readonly previewQuantity = signal('2');

  readonly submitting = signal(false);
  readonly error = signal<string | null>(null);
  readonly status = signal<string | null>(null);

  readonly showPercentageField = computed(() => {
    const kind = this.discountKind();
    return kind === 'Percentage' || kind === 'MultiBuy';
  });

  readonly showAmountField = computed(
    () => this.discountKind() === 'FixedAmount',
  );

  readonly showBuyGetFields = computed(() => {
    const kind = this.discountKind();
    return kind === 'BuyXGetY' || kind === 'MultiBuy';
  });

  readonly previewResult = computed<PromotionPreview>(() => {
    const unitMinor = parseEgpToMinorUnits(this.previewUnitPriceEgp());
    const qty = Number(this.previewQuantity());
    if (
      unitMinor === null ||
      Number.isNaN(unitMinor) ||
      !Number.isFinite(qty) ||
      qty <= 0
    ) {
      return {
        originalMinorUnits: 0,
        discountMinorUnits: 0,
        finalMinorUnits: 0,
      };
    }

    const wholeQty = Math.floor(qty);
    const originalMinor = unitMinor * wholeQty;
    const kind = this.discountKind();
    const pct = Math.max(0, Math.min(100, Number(this.percentage()) || 0));
    const fixedMinor = parseEgpToMinorUnits(this.amountEgp());
    const buyQty = Math.max(1, Math.floor(Number(this.buyQuantity()) || 1));
    const getQty = Math.max(1, Math.floor(Number(this.getQuantity()) || 1));

    let discountMinor = 0;
    if (kind === 'Percentage') {
      discountMinor = Math.round((originalMinor * pct) / 100);
    } else if (kind === 'FixedAmount') {
      discountMinor =
        fixedMinor !== null && !Number.isNaN(fixedMinor)
          ? Math.min(originalMinor, fixedMinor)
          : 0;
    } else if (kind === 'BuyXGetY') {
      const groupSize = buyQty + getQty;
      const freeUnits = Math.floor(wholeQty / groupSize) * getQty;
      discountMinor = Math.min(originalMinor, freeUnits * unitMinor);
    } else if (kind === 'MultiBuy') {
      const groupSize = Math.max(2, buyQty);
      const discountedUnits =
        Math.floor(wholeQty / groupSize) * Math.min(getQty, groupSize - 1);
      discountMinor = Math.min(
        originalMinor,
        Math.round((discountedUnits * unitMinor * pct) / 100),
      );
    }

    return {
      originalMinorUnits: originalMinor,
      discountMinorUnits: discountMinor,
      finalMinorUnits: Math.max(0, originalMinor - discountMinor),
    };
  });

  t(key: PricingTranslationKey): string {
    return this.localeService.translate(key);
  }

  formatEgp(minorUnits: number): string {
    return formatMinorUnitsToEgp(minorUnits);
  }

  onDiscountKindChange(kind: PromotionDiscountKind): void {
    this.discountKind.set(kind);
    if (kind === 'BuyXGetY') {
      this.buyQuantity.set('1');
      this.getQuantity.set('1');
      this.percentage.set('100');
    } else if (kind === 'MultiBuy') {
      this.buyQuantity.set('2');
      this.getQuantity.set('1');
      this.percentage.set('50');
    }
  }

  submit(): void {
    this.error.set(null);
    this.status.set(null);

    const storeId = this.storeId().trim();
    if (!storeId) {
      this.error.set(this.t('promotions.validationStoreIdRequired'));
      return;
    }

    const name = this.name().trim();
    if (!name) {
      this.error.set(this.t('promotions.validationNameRequired'));
      return;
    }

    const startsAtIso = toIsoUtc(this.startsAt());
    const endsAtIso = toIsoUtc(this.endsAt());
    if (!startsAtIso || !endsAtIso || startsAtIso >= endsAtIso) {
      this.error.set(this.t('promotions.validationDateWindowInvalid'));
      return;
    }

    const targetSkuIds = parseSkuIds(this.targetSkusText());
    if (targetSkuIds.length === 0) {
      this.error.set(this.t('promotions.validationSkusRequired'));
      return;
    }

    const kind = this.discountKind();
    const pct = Number(this.percentage());
    if (
      (kind === 'Percentage' || kind === 'MultiBuy') &&
      (!Number.isFinite(pct) || pct <= 0 || pct > 100)
    ) {
      this.error.set(this.t('promotions.validationPercentageInvalid'));
      return;
    }

    const amountMinor = parseEgpToMinorUnits(this.amountEgp());
    if (
      kind === 'FixedAmount' &&
      (amountMinor === null || Number.isNaN(amountMinor) || amountMinor <= 0)
    ) {
      this.error.set(this.t('promotions.validationAmountInvalid'));
      return;
    }

    const buyQty = Math.floor(Number(this.buyQuantity()));
    const getQty = Math.floor(Number(this.getQuantity()));
    if (
      (kind === 'BuyXGetY' || kind === 'MultiBuy') &&
      (!Number.isFinite(buyQty) ||
        !Number.isFinite(getQty) ||
        buyQty <= 0 ||
        getQty <= 0)
    ) {
      this.error.set(this.t('promotions.validationBuyGetInvalid'));
      return;
    }

    const budgetMinor = parseEgpToMinorUnits(this.budgetCapEgp());
    if (budgetMinor !== null && Number.isNaN(budgetMinor)) {
      this.error.set(this.t('promotions.validationAmountInvalid'));
      return;
    }

    const request: CreatePromotionRequest = {
      storeId,
      name,
      stage: this.stage(),
      stackingGroup: this.stackingGroup(),
      priority: Math.floor(Number(this.priority()) || 10),
      startsAt: startsAtIso,
      endsAt: endsAtIso,
      totalBudgetMinorUnits: budgetMinor,
      budgetCurrencyCode: 'EGP',
      allowsCouponStacking: this.allowsCouponStacking(),
      rule: {
        discountKind: kind,
        percentage: kind === 'Percentage' || kind === 'MultiBuy' ? pct : 0,
        amountMinorUnits: kind === 'FixedAmount' ? amountMinor : null,
        maxDiscountMinorUnits: null,
        minimumBasketMinorUnits: null,
        buyQuantity: kind === 'BuyXGetY' || kind === 'MultiBuy' ? buyQty : null,
        getQuantity: kind === 'BuyXGetY' || kind === 'MultiBuy' ? getQty : null,
        currencyCode: 'EGP',
        funding: 'Vendor',
        targetSkuIds,
      },
    };

    this.submitting.set(true);
    this.pricingService.createPromotion(request).subscribe({
      next: (promo) => {
        this.submitting.set(false);
        this.status.set(this.t('promotions.promotionCreated'));
        this.created.emit(promo);
      },
      error: (err: unknown) => {
        this.submitting.set(false);
        this.error.set(mapPricingProblemDetails(err, (k) => this.t(k)));
      },
    });
  }
}
