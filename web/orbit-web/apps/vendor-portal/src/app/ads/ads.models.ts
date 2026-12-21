import { SupportedLocale } from '@orbit-web/shared/i18n';

export const UUID_PATTERN =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const MAX_CAMPAIGN_NAME_LENGTH = 120;
export const MAX_CREATIVE_URL_LENGTH = 512;

export const PAYMENT_METHODS = ['card', 'meeza', 'wallet', 'fawry'] as const;
export type AdPaymentMethod = (typeof PAYMENT_METHODS)[number];

export type PlacementBookingStatus =
  | 'Booked'
  | 'Active'
  | 'Expired'
  | 'Cancelled';

export type CampaignStatus =
  | 'Draft'
  | 'Active'
  | 'Paused'
  | 'BudgetExhausted'
  | 'Ended';

export type AdsSectionTab = 'wallet' | 'placements' | 'campaigns';

export interface AdWalletDto {
  readonly walletId: string;
  readonly storeId: string;
  readonly balanceMinorUnits: number;
  readonly lowBalanceThresholdMinorUnits: number;
  readonly currencyCode: string;
  readonly updatedAt: string;
}

export interface WalletEntryDto {
  readonly entryId: string;
  readonly walletId: string;
  readonly direction: 'Credit' | 'Debit' | string;
  readonly kind: string;
  readonly amountMinorUnits: number;
  readonly balanceAfterMinorUnits: number;
  readonly currencyCode: string;
  readonly reference: string;
  readonly occurredAt: string;
}

export interface AdWalletOverviewResponse {
  readonly wallet: AdWalletDto;
  readonly entries: readonly WalletEntryDto[];
}

export interface TopUpAdWalletRequest {
  readonly amountMinorUnits: number;
  readonly currencyCode: string;
  readonly paymentMethod: AdPaymentMethod;
}

export interface TopUpAdWalletResponse {
  readonly topUpId: string;
  readonly paymentIntentId: string;
  readonly amountMinorUnits: number;
  readonly currencyCode: string;
  readonly clientToken: string | null;
  readonly redirectUrl: string | null;
}

export interface TransferFromSalesBalanceRequest {
  readonly amountMinorUnits: number;
  readonly currencyCode: string;
}

export interface TransferFromSalesBalanceResponse {
  readonly walletId: string;
  readonly entryId: string;
  readonly newBalanceMinorUnits: number;
  readonly currencyCode: string;
  readonly reference: string;
}

export interface PlacementSlotDto {
  readonly slotId: string;
  readonly code: string;
  readonly nameEn: string;
  readonly nameAr: string;
  readonly dailyRateMinorUnits: number;
  readonly currencyCode: string;
  readonly minDurationDays: number;
  readonly maxDurationDays: number;
  readonly isActive: boolean;
}

export interface PlacementBookingDto {
  readonly bookingId: string;
  readonly slotId: string;
  readonly storeId: string;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly totalFeeMinorUnits: number;
  readonly currencyCode: string;
  readonly creativeUrl: string | null;
  readonly status: PlacementBookingStatus;
}

export interface PlacementCalendarResponse {
  readonly bookings: readonly PlacementBookingDto[];
}

export interface BookPlacementRequest {
  readonly slotId: string;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly creativeUrl: string | null;
}

export interface BookPlacementResponse {
  readonly bookingId: string;
  readonly slotId: string;
  readonly storeId: string;
  readonly startsAt: string;
  readonly endsAt: string;
  readonly totalFeeMinorUnits: number;
  readonly currencyCode: string;
  readonly walletBalanceAfterMinorUnits: number;
}

export interface CancelPlacementRequest {
  readonly reason: string | null;
}

export interface CancelPlacementResponse {
  readonly bookingId: string;
  readonly refundMinorUnits: number;
  readonly currencyCode: string;
}

export interface CampaignPerformanceDto {
  readonly campaignId: string;
  readonly storeId: string;
  readonly name: string;
  readonly status: CampaignStatus;
  readonly maxCpcMinorUnits: number;
  readonly dailyBudgetLimitMinorUnits: number;
  readonly dailyBudgetSpentMinorUnits: number;
  readonly currencyCode: string;
  readonly budgetDate: string;
  readonly scheduleStartsAt: string | null;
  readonly scheduleEndsAt: string | null;
  readonly impressions?: number;
  readonly clicks?: number;
  readonly spendMinorUnits?: number;
  readonly conversions?: number;
  readonly revenueMinorUnits?: number;
}

export interface CreateCampaignRequest {
  readonly name: string;
  readonly maxCpcMinorUnits: number;
  readonly dailyBudgetLimitMinorUnits: number;
  readonly currencyCode: string;
  readonly targetProductId: string | null;
  readonly scheduleStartsAt: string | null;
  readonly scheduleEndsAt: string | null;
}

export interface UpdateCampaignControlsRequest {
  readonly maxCpcMinorUnits: number;
  readonly dailyBudgetLimitMinorUnits: number;
}

export interface UpdateCampaignStatusRequest {
  readonly status: 'Active' | 'Paused';
}

export interface CalendarDayCell {
  readonly isoDate: string;
  readonly dayNumber: number;
  readonly state: 'available' | 'booked' | 'selected' | 'past';
  readonly disabled: boolean;
}

export interface PlacementFeeEstimate {
  readonly days: number;
  readonly totalFeeMinorUnits: number;
  readonly valid: boolean;
  readonly reason: 'invalidRange' | 'belowMin' | 'aboveMax' | 'overlap' | null;
}

export function currencyDecimals(currencyCode: string): number {
  const code = currencyCode.toUpperCase();
  return code === 'KWD' || code === 'BHD' || code === 'OMR' ? 3 : 2;
}

export function formatMinorUnits(
  minorUnits: number,
  currencyCode: string,
  locale: SupportedLocale,
): string {
  const code = currencyCode.toUpperCase();
  const decimals = currencyDecimals(code);
  const amount = minorUnits / Math.pow(10, decimals);
  return new Intl.NumberFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    style: 'currency',
    currency: code,
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  }).format(amount);
}

export function parseMajorToMinorUnits(
  raw: string,
  currencyCode: string,
): number | null {
  const trimmed = raw.trim();
  if (!/^\d+(?:\.\d{1,3})?$/.test(trimmed)) {
    return null;
  }
  const decimals = currencyDecimals(currencyCode);
  const [wholePart, fracPart = ''] = trimmed.split('.');
  if (fracPart.length > decimals) {
    return null;
  }
  const minor =
    Number(wholePart) * Math.pow(10, decimals) +
    Number(fracPart.padEnd(decimals, '0'));
  return Number.isSafeInteger(minor) && minor > 0 ? minor : null;
}

export function formatMinorToMajorInput(
  minorUnits: number,
  currencyCode: string,
): string {
  const decimals = currencyDecimals(currencyCode);
  return (minorUnits / Math.pow(10, decimals)).toFixed(decimals);
}

export function isWalletLow(wallet: AdWalletDto | null): boolean {
  if (!wallet) {
    return false;
  }
  return wallet.balanceMinorUnits <= wallet.lowBalanceThresholdMinorUnits;
}

export function calculateCtr(
  clicks?: number,
  impressions?: number,
): number | null {
  if (
    clicks === undefined ||
    impressions === undefined ||
    impressions <= 0 ||
    clicks < 0
  ) {
    return null;
  }
  return clicks / impressions;
}

export function calculateRoas(
  revenueMinorUnits?: number,
  spendMinorUnits?: number,
): number | null {
  if (
    revenueMinorUnits === undefined ||
    spendMinorUnits === undefined ||
    spendMinorUnits <= 0 ||
    revenueMinorUnits < 0
  ) {
    return null;
  }
  return revenueMinorUnits / spendMinorUnits;
}

export function formatPercent(rate: number, locale: SupportedLocale): string {
  return new Intl.NumberFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    style: 'percent',
    minimumFractionDigits: 1,
    maximumFractionDigits: 2,
  }).format(rate);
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

export function toIsoDateUtc(date: Date): string {
  return date.toISOString().slice(0, 10);
}

export function toUtcDayStartIso(isoDate: string): string {
  return `${isoDate}T00:00:00Z`;
}

export function toUtcExclusiveEndIso(isoEndDate: string): string {
  const parsed = new Date(`${isoEndDate}T00:00:00Z`);
  parsed.setUTCDate(parsed.getUTCDate() + 1);
  return parsed.toISOString().replace('.000Z', 'Z');
}

function isBookingBlocking(status: PlacementBookingStatus): boolean {
  return status === 'Booked' || status === 'Active';
}

export function isDateBooked(
  isoDate: string,
  bookings: readonly PlacementBookingDto[],
): boolean {
  const dayMs = Date.parse(`${isoDate}T00:00:00Z`);
  return bookings.some((booking) => {
    if (!isBookingBlocking(booking.status)) {
      return false;
    }
    const startMs = Date.parse(booking.startsAt);
    const endMs = Date.parse(booking.endsAt);
    return dayMs >= startMs && dayMs < endMs;
  });
}

export function buildMonthCalendarDays(
  year: number,
  monthIndex: number,
  bookings: readonly PlacementBookingDto[],
  selectedStart: string | null,
  selectedEnd: string | null,
  todayIso: string,
): CalendarDayCell[] {
  const daysInMonth = new Date(Date.UTC(year, monthIndex + 1, 0)).getUTCDate();
  const cells: CalendarDayCell[] = [];

  for (let day = 1; day <= daysInMonth; day++) {
    const isoDate = toIsoDateUtc(new Date(Date.UTC(year, monthIndex, day)));
    const past = isoDate < todayIso;
    const booked = isDateBooked(isoDate, bookings);
    const inSelectedRange =
      selectedStart !== null &&
      ((selectedEnd === null && isoDate === selectedStart) ||
        (selectedEnd !== null &&
          isoDate >= selectedStart &&
          isoDate <= selectedEnd));

    const state: CalendarDayCell['state'] = booked
      ? 'booked'
      : past
        ? 'past'
        : inSelectedRange
          ? 'selected'
          : 'available';

    cells.push({
      isoDate,
      dayNumber: day,
      state,
      disabled: past || booked,
    });
  }

  return cells;
}

export function estimatePlacementFee(
  slot: PlacementSlotDto | null,
  startsAtDate: string,
  endsAtDate: string,
  bookings: readonly PlacementBookingDto[],
): PlacementFeeEstimate | null {
  if (!slot || !startsAtDate || !endsAtDate) {
    return null;
  }
  const startMs = Date.parse(`${startsAtDate}T00:00:00Z`);
  const endMs = Date.parse(`${endsAtDate}T00:00:00Z`);
  if (Number.isNaN(startMs) || Number.isNaN(endMs) || endMs < startMs) {
    return {
      days: 0,
      totalFeeMinorUnits: 0,
      valid: false,
      reason: 'invalidRange',
    };
  }

  const days = Math.floor((endMs - startMs) / 86_400_000) + 1;
  const totalFeeMinorUnits = days * slot.dailyRateMinorUnits;

  if (days < slot.minDurationDays) {
    return { days, totalFeeMinorUnits, valid: false, reason: 'belowMin' };
  }
  if (days > slot.maxDurationDays) {
    return { days, totalFeeMinorUnits, valid: false, reason: 'aboveMax' };
  }

  for (let i = 0; i < days; i++) {
    const cursor = new Date(startMs);
    cursor.setUTCDate(cursor.getUTCDate() + i);
    if (isDateBooked(toIsoDateUtc(cursor), bookings)) {
      return { days, totalFeeMinorUnits, valid: false, reason: 'overlap' };
    }
  }

  return { days, totalFeeMinorUnits, valid: true, reason: null };
}
