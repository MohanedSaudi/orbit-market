import { SupportedLocale } from '@orbit-web/shared/i18n';

export interface VendorSalesTotals {
  readonly completedOrderCount: number;
  readonly cancelledOrderCount: number;
  readonly grossSalesMinorUnits: number;
  readonly cancelledMinorUnits: number;
  readonly commissionMinorUnits: number;
  readonly escrowReleasedMinorUnits: number;
  readonly netSalesMinorUnits: number;
}

export interface VendorDailySalesPoint {
  readonly saleDate: string;
  readonly completedOrderCount: number;
  readonly cancelledOrderCount: number;
  readonly grossSalesMinorUnits: number;
  readonly cancelledMinorUnits: number;
  readonly commissionMinorUnits: number;
  readonly escrowReleasedMinorUnits: number;
  readonly netSalesMinorUnits: number;
}

export interface VendorPayoutForecast {
  readonly currencyCode: string;
  readonly availableForPayoutMinorUnits: number;
  readonly pendingEscrowMinorUnits: number;
  readonly projectedNextPayoutMinorUnits: number;
  readonly balanceAsOfUtc: string;
}

export interface VendorDashboardResponse {
  readonly storeId: string;
  readonly currencyCode: string;
  readonly fromDate: string;
  readonly toDate: string;
  readonly todaySales: VendorSalesTotals;
  readonly periodSales: VendorSalesTotals;
  readonly dailySales: readonly VendorDailySalesPoint[];
  readonly payoutForecast: VendorPayoutForecast;
  readonly asOfUtc: string;
  readonly maxStalenessSeconds: number;
  readonly isFresh: boolean;
}

export interface VendorDashboardQuery {
  readonly fromDate?: string | null;
  readonly toDate?: string | null;
  readonly currency?: string | null;
}

export const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const THREE_DECIMAL_CURRENCIES = new Set([
  'BHD',
  'IQD',
  'JOD',
  'KWD',
  'LYD',
  'OMR',
  'TND',
]);

export function formatMinorUnits(
  minorUnits: number,
  currencyCode: string,
  locale: SupportedLocale,
): string {
  const code = currencyCode.trim().toUpperCase() || 'EGP';
  const decimals = THREE_DECIMAL_CURRENCIES.has(code) ? 3 : 2;
  const amount = minorUnits / 10 ** decimals;
  try {
    return new Intl.NumberFormat(locale, {
      style: 'currency',
      currency: code,
      minimumFractionDigits: decimals,
      maximumFractionDigits: decimals,
    }).format(amount);
  } catch {
    return `${code} ${amount.toFixed(decimals)}`;
  }
}

export function formatUtcTimestamp(
  isoUtc: string,
  locale: SupportedLocale,
): string {
  const parsed = new Date(isoUtc);
  if (Number.isNaN(parsed.getTime())) {
    return isoUtc;
  }
  return new Intl.DateTimeFormat(locale, {
    dateStyle: 'medium',
    timeStyle: 'medium',
    timeZone: 'UTC',
  }).format(parsed);
}
