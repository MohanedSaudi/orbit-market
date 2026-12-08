import {
  ChangeDetectionStrategy,
  Component,
  inject,
  input,
  OnInit,
  output,
  signal,
} from '@angular/core';
import {
  OptInPlatformCampaignRequest,
  PlatformCampaignDto,
  PricingService,
  PromotionDto,
} from '@orbit-web/shared/data-access';
import { LocaleService, PricingTranslationKey } from '@orbit-web/shared/i18n';
import {
  mapPricingProblemDetails,
  parseEgpToMinorUnits,
  parseSkuIds,
  toIsoUtc,
  toLocalDateTimeInput,
} from './promotions.utils';

@Component({
  selector: 'orbit-platform-campaigns',
  standalone: true,
  templateUrl: './platform-campaigns.component.html',
  styleUrl: './platform-campaigns.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PlatformCampaignsComponent implements OnInit {
  private readonly pricingService = inject(PricingService);
  private readonly localeService = inject(LocaleService);

  readonly storeId = input.required<string>();
  readonly optedIn = output<PromotionDto>();

  readonly isRtl = this.localeService.isRtl;

  readonly campaigns = signal<readonly PlatformCampaignDto[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly selectedCampaign = signal<PlatformCampaignDto | null>(null);
  readonly optInName = signal('');
  readonly optInPercentage = signal('20');
  readonly optInBudgetEgp = signal('1000.00');
  readonly optInStartsAt = signal('');
  readonly optInEndsAt = signal('');
  readonly optInSkusText = signal('');
  readonly optInSubmitting = signal(false);
  readonly optInError = signal<string | null>(null);
  readonly optInStatus = signal<string | null>(null);

  ngOnInit(): void {
    this.loadCampaigns();
  }

  t(key: PricingTranslationKey): string {
    return this.localeService.translate(key);
  }

  loadCampaigns(): void {
    this.loading.set(true);
    this.error.set(null);
    this.pricingService.listCampaigns({ activeOnly: true }).subscribe({
      next: (list) => {
        this.campaigns.set(list);
        this.loading.set(false);
      },
      error: (err: unknown) => {
        this.loading.set(false);
        this.error.set(mapPricingProblemDetails(err, (k) => this.t(k)));
      },
    });
  }

  openOptIn(campaign: PlatformCampaignDto): void {
    this.selectedCampaign.set(campaign);
    this.optInName.set(`${campaign.name} - Store Promo`);
    this.optInStartsAt.set(toLocalDateTimeInput(campaign.startsAt));
    this.optInEndsAt.set(toLocalDateTimeInput(campaign.endsAt));
    this.optInError.set(null);
    this.optInStatus.set(null);
  }

  cancelOptIn(): void {
    this.selectedCampaign.set(null);
    this.optInError.set(null);
  }

  submitOptIn(): void {
    const campaign = this.selectedCampaign();
    if (!campaign) {
      return;
    }

    this.optInError.set(null);
    this.optInStatus.set(null);

    const storeId = this.storeId().trim();
    if (!storeId) {
      this.optInError.set(this.t('promotions.validationStoreIdRequired'));
      return;
    }

    const name = this.optInName().trim();
    if (!name) {
      this.optInError.set(this.t('promotions.validationNameRequired'));
      return;
    }

    const targetSkuIds = parseSkuIds(this.optInSkusText());
    if (targetSkuIds.length === 0) {
      this.optInError.set(this.t('promotions.validationSkusRequired'));
      return;
    }

    const pct = Number(this.optInPercentage());
    if (!Number.isFinite(pct) || pct <= 0 || pct > 100) {
      this.optInError.set(this.t('promotions.validationPercentageInvalid'));
      return;
    }

    const budgetMinor = parseEgpToMinorUnits(this.optInBudgetEgp());
    if (budgetMinor === null || Number.isNaN(budgetMinor) || budgetMinor <= 0) {
      this.optInError.set(this.t('promotions.validationAmountInvalid'));
      return;
    }

    const startsAtIso = toIsoUtc(this.optInStartsAt()) || campaign.startsAt;
    const endsAtIso = toIsoUtc(this.optInEndsAt()) || campaign.endsAt;
    if (startsAtIso >= endsAtIso) {
      this.optInError.set(this.t('promotions.validationDateWindowInvalid'));
      return;
    }

    const request: OptInPlatformCampaignRequest = {
      storeId,
      name,
      stage: 'Item',
      stackingGroup: 'Exclusive',
      priority: 1,
      startsAt: startsAtIso,
      endsAt: endsAtIso,
      totalBudgetMinorUnits: budgetMinor,
      budgetCurrencyCode: 'EGP',
      allowsCouponStacking: false,
      rule: {
        discountKind: 'Percentage',
        percentage: pct,
        amountMinorUnits: null,
        maxDiscountMinorUnits: null,
        minimumBasketMinorUnits: null,
        buyQuantity: null,
        getQuantity: null,
        currencyCode: 'EGP',
        funding: 'Vendor',
        targetSkuIds,
      },
    };

    this.optInSubmitting.set(true);
    this.pricingService.optInCampaign(campaign.campaignId, request).subscribe({
      next: (promo) => {
        this.optInSubmitting.set(false);
        this.optInStatus.set(this.t('promotions.optInSuccess'));
        this.selectedCampaign.set(null);
        this.optedIn.emit(promo);
      },
      error: (err: unknown) => {
        this.optInSubmitting.set(false);
        this.optInError.set(mapPricingProblemDetails(err, (k) => this.t(k)));
      },
    });
  }
}
