import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
} from '@angular/core';
import { PromotionDto } from '@orbit-web/shared/data-access';
import {
  getCurrencyMinorDecimals,
  LocaleService,
} from '@orbit-web/shared/i18n';

@Component({
  selector: 'orbit-listing-promo-badge',
  templateUrl: './listing-promo-badge.component.html',
  styleUrl: './listing-promo-badge.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ListingPromoBadgeComponent {
  private readonly localeService = inject(LocaleService);

  readonly promotion = input<PromotionDto | null>(null);

  protected readonly isVisible = computed(() => {
    const promo = this.promotion();
    if (!promo || !promo.isActive || promo.expiredAt !== null) {
      return false;
    }
    const endsAtMs = Date.parse(promo.endsAt);
    return Number.isNaN(endsAtMs) || endsAtMs > Date.now();
  });

  protected readonly badgeLabel = computed(() => {
    const promo = this.promotion();
    if (!promo) {
      return '';
    }
    const isArabic = this.localeService.locale() === 'ar-EG';
    const rule = promo.rule;

    switch (rule.discountKind) {
      case 'Percentage':
        return isArabic ? `خصم ${rule.percentage}%` : `${rule.percentage}% OFF`;
      case 'FixedAmount': {
        const decimals = getCurrencyMinorDecimals(rule.currencyCode);
        const amount = (rule.amountMinorUnits ?? 0) / 10 ** decimals;
        const major = Number.isInteger(amount)
          ? amount.toFixed(0)
          : amount.toFixed(decimals);
        return isArabic
          ? `خصم ${major} ${rule.currencyCode}`
          : `${major} ${rule.currencyCode} OFF`;
      }
      case 'FreeShipping':
        return isArabic ? 'شحن مجاني' : 'Free Shipping';
      case 'BuyXGetY':
        return isArabic
          ? `اشترِ ${rule.buyQuantity ?? 1} واحصل على ${rule.getQuantity ?? 1}`
          : `Buy ${rule.buyQuantity ?? 1} Get ${rule.getQuantity ?? 1}`;
      default:
        return promo.name;
    }
  });
}
