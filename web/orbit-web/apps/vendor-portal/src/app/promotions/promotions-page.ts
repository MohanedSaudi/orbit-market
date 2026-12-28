import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  CouponDto,
  PricingService,
  PromotionDto,
} from '@orbit-web/shared/data-access';
import { LocaleService, PricingTranslationKey } from '@orbit-web/shared/i18n';
import { CouponBuilderComponent } from './coupon-builder.component';
import { PlatformCampaignsComponent } from './platform-campaigns.component';
import { PromotionsBuilderComponent } from './promotions-builder.component';
import {
  formatMinorUnitsToEgp,
  mapPricingProblemDetails,
} from './promotions.utils';

export type PromotionsTab =
  | 'list'
  | 'create-promotion'
  | 'create-coupon'
  | 'campaigns';

@Component({
  selector: 'orbit-promotions-page',
  standalone: true,
  imports: [
    PromotionsBuilderComponent,
    CouponBuilderComponent,
    PlatformCampaignsComponent,
  ],
  templateUrl: './promotions-page.html',
  styleUrl: './promotions-page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PromotionsPage {
  private readonly pricingService = inject(PricingService);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly isRtl = this.localeService.isRtl;

  readonly storeId = signal('');
  readonly activeTab = signal<PromotionsTab>('list');
  readonly promotions = signal<readonly PromotionDto[]>([]);
  readonly coupons = signal<readonly CouponDto[]>([]);
  readonly loadingList = signal(false);
  readonly listError = signal<string | null>(null);

  t(key: PricingTranslationKey): string {
    return this.localeService.translate(key);
  }

  formatEgp(minorUnits: number): string {
    return formatMinorUnitsToEgp(minorUnits);
  }

  loadStoreItems(): void {
    const id = this.storeId().trim();
    if (!id) {
      this.listError.set(this.t('promotions.validationStoreIdRequired'));
      return;
    }

    this.listError.set(null);
    this.loadingList.set(true);

    this.pricingService
      .listPromotions({ storeId: id, activeOnly: false })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => {
          this.promotions.set(items);
          this.loadingList.set(false);
        },
        error: (err: unknown) => {
          this.loadingList.set(false);
          this.listError.set(mapPricingProblemDetails(err, (k) => this.t(k)));
        },
      });

    this.pricingService
      .listCoupons({ storeId: id, activeOnly: false })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (items) => this.coupons.set(items),
        error: (err: unknown) =>
          this.listError.set(mapPricingProblemDetails(err, (k) => this.t(k))),
      });
  }

  togglePromotion(promo: PromotionDto): void {
    const call = promo.isActive
      ? this.pricingService.deactivatePromotion(promo.promotionId)
      : this.pricingService.activatePromotion(promo.promotionId);

    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => {
        this.promotions.update((list) =>
          list.map((p) =>
            p.promotionId === updated.promotionId ? updated : p,
          ),
        );
      },
      error: (err: unknown) => {
        this.listError.set(mapPricingProblemDetails(err, (k) => this.t(k)));
      },
    });
  }

  toggleCoupon(coupon: CouponDto): void {
    const call = coupon.isActive
      ? this.pricingService.deactivateCoupon(coupon.couponId)
      : this.pricingService.activateCoupon(coupon.couponId);

    call.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (updated) => {
        this.coupons.update((list) =>
          list.map((c) => (c.couponId === updated.couponId ? updated : c)),
        );
      },
      error: (err: unknown) => {
        this.listError.set(mapPricingProblemDetails(err, (k) => this.t(k)));
      },
    });
  }

  onPromotionCreated(promo: PromotionDto): void {
    this.promotions.update((list) => [promo, ...list]);
    this.activeTab.set('list');
  }

  onCouponCreated(coupon: CouponDto): void {
    this.coupons.update((list) => [coupon, ...list]);
    this.activeTab.set('list');
  }
}
