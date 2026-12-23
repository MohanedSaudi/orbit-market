export interface SponsoredSlotDto {
  readonly campaignId: string;
  readonly storeId: string;
  readonly productId: string;
  readonly slotPosition: number;
  readonly clickToken: string;
  readonly tokenExpiresAt: string;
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
  readonly status: string;
}

export interface RecordAdClickRequest {
  readonly clickToken: string;
}

export interface RecordAdClickResponse {
  readonly accepted: boolean;
  readonly charged?: boolean;
}

export type AdSlotCode = 'HOMEPAGE_HERO' | 'CATEGORY_TOP' | string;

export interface SponsoredSlotsQueryParams {
  readonly q?: string;
  readonly categoryId?: string;
  readonly maxSlots?: number;
}

export function isTokenExpired(
  tokenExpiresAt: string,
  nowMs: number = Date.now(),
): boolean {
  const expiresAtMs = Date.parse(tokenExpiresAt);
  if (Number.isNaN(expiresAtMs)) {
    return true;
  }
  return expiresAtMs <= nowMs;
}
