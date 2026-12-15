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
import { TierPlanApiClient } from './tier-plan.api';
import {
  calculateEffectiveCommissionRate,
  DEFAULT_GOLD_THRESHOLDS,
  DEFAULT_PRO_COMMISSION_REDUCTION_RATE,
  DEFAULT_PRO_PLAN_CURRENCY,
  DEFAULT_PRO_PLAN_FEE_MINOR_UNITS,
  DEFAULT_SILVER_THRESHOLDS,
  formatMinorUnits,
  formatPercent,
  formatUtcTimestamp,
  UUID_PATTERN,
  VendorTier,
  VendorTierPlanResponse,
} from './tier-plan.models';
import {
  TierPlanTranslationKey,
  translateTierPlan,
} from './tier-plan.translations';

interface KpiRow {
  readonly id: string;
  readonly labelKey: TierPlanTranslationKey;
  readonly currentDisplay: string;
  readonly silverDisplay: string;
  readonly goldDisplay: string;
  readonly statusKey: TierPlanTranslationKey;
  readonly statusClass: 'gold' | 'silver' | 'below';
}

@Component({
  selector: 'orbit-tier-plan',
  standalone: true,
  imports: [],
  templateUrl: './tier-plan.component.html',
  styleUrl: './tier-plan.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '[attr.dir]': "isRtl() ? 'rtl' : 'ltr'",
  },
})
export class TierPlanComponent implements OnInit {
  private readonly api = inject(TierPlanApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);
  private readonly destroyRef = inject(DestroyRef);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;

  readonly storeIdInput = signal<string>('');
  readonly activeStoreId = signal<string | null>(null);
  readonly loading = signal<boolean>(false);
  readonly subscribing = signal<boolean>(false);
  readonly data = signal<VendorTierPlanResponse | null>(null);
  readonly errorMessage = signal<string | null>(null);
  readonly subscribeSuccess = signal<boolean>(false);

  readonly kpiRows = computed<KpiRow[]>(() => {
    const state = this.data();
    if (!state) {
      return [];
    }
    const loc = this.locale();
    const m = state.metrics;
    const silver = state.silverThresholds ?? DEFAULT_SILVER_THRESHOLDS;
    const gold = state.goldThresholds ?? DEFAULT_GOLD_THRESHOLDS;

    const minRow = (
      id: string,
      labelKey: TierPlanTranslationKey,
      val: number,
      sTarget: number,
      gTarget: number,
      fmt: (n: number) => string,
    ): KpiRow => {
      const meetsGold = val >= gTarget;
      const meetsSilver = val >= sTarget;
      return {
        id,
        labelKey,
        currentDisplay: fmt(val),
        silverDisplay: `>= ${fmt(sTarget)}`,
        goldDisplay: `>= ${fmt(gTarget)}`,
        statusKey: meetsGold
          ? 'tierPlan.statusGoldMet'
          : meetsSilver
            ? 'tierPlan.statusSilverMet'
            : 'tierPlan.statusBelowSilver',
        statusClass: meetsGold ? 'gold' : meetsSilver ? 'silver' : 'below',
      };
    };

    const maxRow = (
      id: string,
      labelKey: TierPlanTranslationKey,
      val: number,
      sTarget: number,
      gTarget: number,
    ): KpiRow => {
      const meetsGold = val <= gTarget;
      const meetsSilver = val <= sTarget;
      return {
        id,
        labelKey,
        currentDisplay: formatPercent(val, loc),
        silverDisplay: `<= ${formatPercent(sTarget, loc)}`,
        goldDisplay: `<= ${formatPercent(gTarget, loc)}`,
        statusKey: meetsGold
          ? 'tierPlan.statusGoldMet'
          : meetsSilver
            ? 'tierPlan.statusSilverMet'
            : 'tierPlan.statusBelowSilver',
        statusClass: meetsGold ? 'gold' : meetsSilver ? 'silver' : 'below',
      };
    };

    return [
      minRow(
        'orders',
        'tierPlan.metricOrders',
        m.completedOrders,
        silver.minCompletedOrders,
        gold.minCompletedOrders,
        (n) => String(n),
      ),
      minRow(
        'rating',
        'tierPlan.metricRating',
        m.averageRating,
        silver.minAverageRating,
        gold.minAverageRating,
        (n) => n.toFixed(2),
      ),
      maxRow(
        'cancellation',
        'tierPlan.metricCancellation',
        m.cancellationRate,
        silver.maxCancellationRate,
        gold.maxCancellationRate,
      ),
      maxRow(
        'late-shipment',
        'tierPlan.metricLateShipment',
        m.lateShipmentRate,
        silver.maxLateShipmentRate,
        gold.maxLateShipmentRate,
      ),
      maxRow(
        'faulty-return',
        'tierPlan.metricFaultyReturn',
        m.faultyReturnRate,
        silver.maxFaultyReturnRate,
        gold.maxFaultyReturnRate,
      ),
    ];
  });

  readonly proPreviewRate = computed<number | null>(() => {
    const state = this.data();
    if (!state || state.subscription.plan === 'Pro') {
      return null;
    }
    const proReduction =
      state.proCommissionReductionRate ?? DEFAULT_PRO_COMMISSION_REDUCTION_RATE;
    return calculateEffectiveCommissionRate(
      state.commission.categoryBaseRate,
      state.commission.tierReductionRate,
      proReduction,
      state.commission.globalFloorRate,
    );
  });

  ngOnInit(): void {
    const resolved =
      this.route.snapshot.paramMap.get('storeId')?.trim() ||
      this.route.snapshot.queryParamMap.get('storeId')?.trim() ||
      '';
    if (resolved) {
      this.storeIdInput.set(resolved);
      if (UUID_PATTERN.test(resolved)) {
        this.loadData(resolved);
      }
    }
  }

  t(key: TierPlanTranslationKey): string {
    return translateTierPlan(this.locale(), key);
  }

  tierLabel(tier: VendorTier): string {
    switch (tier) {
      case 'Gold':
        return this.t('tierPlan.tierGold');
      case 'Silver':
        return this.t('tierPlan.tierSilver');
      default:
        return this.t('tierPlan.tierBronze');
    }
  }

  pct(rate: number): string {
    return formatPercent(rate, this.locale());
  }

  proFeeDisplay(state: VendorTierPlanResponse): string {
    const fee =
      state.subscription.monthlyFeeMinorUnits ??
      state.proMonthlyFeeMinorUnits ??
      DEFAULT_PRO_PLAN_FEE_MINOR_UNITS;
    const currency =
      state.subscription.currencyCode ??
      state.proCurrencyCode ??
      DEFAULT_PRO_PLAN_CURRENCY;
    return formatMinorUnits(fee, currency, this.locale());
  }

  timestamp(isoUtc: string): string {
    return formatUtcTimestamp(isoUtc, this.locale());
  }

  onStoreIdInput(event: Event): void {
    this.storeIdInput.set((event.target as HTMLInputElement).value);
    this.errorMessage.set(null);
  }

  submitLoad(): void {
    const trimmed = this.storeIdInput().trim();
    if (!UUID_PATTERN.test(trimmed)) {
      this.errorMessage.set(this.t('tierPlan.storeIdInvalid'));
      return;
    }
    this.loadData(trimmed);
  }

  refresh(): void {
    const storeId = this.activeStoreId();
    if (storeId) {
      this.loadData(storeId);
    }
  }

  subscribePro(): void {
    const storeId = this.activeStoreId();
    if (!storeId || this.subscribing()) {
      return;
    }
    this.subscribing.set(true);
    this.errorMessage.set(null);
    this.subscribeSuccess.set(false);

    this.api
      .subscribeProPlan(storeId)
      .pipe(
        finalize(() => this.subscribing.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (subscription) => {
          const current = this.data();
          if (current) {
            const effectiveRate = calculateEffectiveCommissionRate(
              current.commission.categoryBaseRate,
              current.commission.tierReductionRate,
              subscription.commissionReductionRate,
              current.commission.globalFloorRate,
            );
            this.data.set({
              ...current,
              subscription,
              commission: {
                ...current.commission,
                planReductionRate: subscription.commissionReductionRate,
                effectiveRate,
              },
            });
          }
          this.subscribeSuccess.set(true);
        },
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('tierPlan.errorFallback'),
          );
        },
      });
  }

  private loadData(storeId: string): void {
    this.activeStoreId.set(storeId);
    this.loading.set(true);
    this.errorMessage.set(null);
    this.subscribeSuccess.set(false);

    this.api
      .getTierAndPlan(storeId)
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (response) => this.data.set(response),
        error: (err: unknown) => {
          const problem = extractProblemDetails(err);
          this.errorMessage.set(
            problem?.detail ??
              problem?.title ??
              this.t('tierPlan.errorFallback'),
          );
        },
      });
  }
}
