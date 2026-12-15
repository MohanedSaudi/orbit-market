import { SupportedLocale } from '@orbit-web/shared/i18n';

export const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export type VendorTier = 'Bronze' | 'Silver' | 'Gold';
export type VendorPlan = 'Free' | 'Pro';

export interface RollingMetricsSnapshotDto {
  readonly windowStart: string;
  readonly windowEnd: string;
  readonly windowDays: number;
  readonly completedOrders: number;
  readonly cancelledOrders: number;
  readonly lateShipments: number;
  readonly faultyReturns: number;
  readonly averageRating: number;
  readonly cancellationRate: number;
  readonly lateShipmentRate: number;
  readonly faultyReturnRate: number;
}

export interface TierThresholdDto {
  readonly minCompletedOrders: number;
  readonly minAverageRating: number;
  readonly maxCancellationRate: number;
  readonly maxLateShipmentRate: number;
  readonly maxFaultyReturnRate: number;
  readonly commissionReductionRate: number;
}

export interface TierGraceWarningDto {
  readonly pendingDowngradeTier: VendorTier;
  readonly qualifiedTier: VendorTier;
  readonly graceEndsAt: string;
  readonly warningIssuedAt: string | null;
}

export interface PlanSubscriptionDto {
  readonly storeId: string;
  readonly plan: VendorPlan;
  readonly monthlyFeeMinorUnits: number | null;
  readonly currencyCode: string | null;
  readonly commissionReductionRate: number;
  readonly startedAt: string | null;
  readonly currentPeriodEndsAt: string | null;
}

export interface CommissionBreakdownDto {
  readonly globalFloorRate: number;
  readonly categoryBaseRate: number;
  readonly tierReductionRate: number;
  readonly planReductionRate: number;
  readonly effectiveRate: number;
}

export interface VendorTierPlanResponse {
  readonly storeId: string;
  readonly currentTier: VendorTier;
  readonly metrics: RollingMetricsSnapshotDto;
  readonly silverThresholds?: TierThresholdDto;
  readonly goldThresholds?: TierThresholdDto;
  readonly graceWarning: TierGraceWarningDto | null;
  readonly subscription: PlanSubscriptionDto;
  readonly commission: CommissionBreakdownDto;
  readonly proMonthlyFeeMinorUnits?: number;
  readonly proCurrencyCode?: string;
  readonly proCommissionReductionRate?: number;
}

export const DEFAULT_SILVER_THRESHOLDS: TierThresholdDto = {
  minCompletedOrders: 100,
  minAverageRating: 4.3,
  maxCancellationRate: 0.03,
  maxLateShipmentRate: 0.05,
  maxFaultyReturnRate: 0.04,
  commissionReductionRate: 0.01,
};

export const DEFAULT_GOLD_THRESHOLDS: TierThresholdDto = {
  minCompletedOrders: 500,
  minAverageRating: 4.6,
  maxCancellationRate: 0.015,
  maxLateShipmentRate: 0.02,
  maxFaultyReturnRate: 0.02,
  commissionReductionRate: 0.02,
};

export const DEFAULT_PRO_PLAN_FEE_MINOR_UNITS = 49_900;
export const DEFAULT_PRO_PLAN_CURRENCY = 'EGP';
export const DEFAULT_PRO_COMMISSION_REDUCTION_RATE = 0.01;
export const DEFAULT_GLOBAL_FLOOR_RATE = 0.03;

export function calculateEffectiveCommissionRate(
  categoryBaseRate: number,
  tierReductionRate: number,
  planReductionRate: number,
  globalFloorRate = DEFAULT_GLOBAL_FLOOR_RATE,
): number {
  const raw = categoryBaseRate - tierReductionRate - planReductionRate;
  return Math.min(1, Math.max(globalFloorRate, raw));
}

export function formatPercent(rate: number, locale: SupportedLocale): string {
  return new Intl.NumberFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    style: 'percent',
    minimumFractionDigits: 1,
    maximumFractionDigits: 2,
  }).format(rate);
}

export function formatMinorUnits(
  minorUnits: number,
  currencyCode: string,
  locale: SupportedLocale,
): string {
  const code = currencyCode.toUpperCase();
  const decimals = code === 'KWD' || code === 'BHD' || code === 'OMR' ? 3 : 2;
  const amount = minorUnits / Math.pow(10, decimals);
  return new Intl.NumberFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    style: 'currency',
    currency: code,
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  }).format(amount);
}

export function formatUtcTimestamp(
  isoUtc: string,
  locale: SupportedLocale,
): string {
  const parsed = new Date(isoUtc);
  if (Number.isNaN(parsed.getTime())) {
    return isoUtc;
  }
  return new Intl.DateTimeFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-GB', {
    dateStyle: 'medium',
    timeStyle: 'short',
    timeZone: 'UTC',
  }).format(parsed);
}
