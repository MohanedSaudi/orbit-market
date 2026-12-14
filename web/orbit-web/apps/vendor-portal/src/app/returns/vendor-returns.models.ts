import { SupportedLocale } from '@orbit-web/shared/i18n';

export type InspectionCondition = 'Good' | 'Damaged';

export interface VendorReturnRequestItem {
  readonly returnRequestId: string;
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly buyerId: string;
  readonly storeId: string;
  readonly status: string;
  readonly reason: string;
  readonly details: string | null;
  readonly photoUrls: readonly string[];
  readonly maxRefundableMinorUnits: number;
  readonly refundMinorUnits: number | null;
  readonly currencyCode: string;
  readonly requestedAt: string;
  readonly approvedAt: string | null;
  readonly rejectedAt: string | null;
  readonly rejectionReason: string | null;
  readonly completedAt: string | null;
  readonly resolutionNote: string | null;
}

export interface ListVendorReturnsResponse {
  readonly storeId: string;
  readonly returns: readonly VendorReturnRequestItem[];
}

export interface RejectReturnRequest {
  readonly rejectionReason: string;
}

export interface CompleteReturnRequest {
  readonly refundAmountMinorUnits?: number | null;
  readonly resolutionNote?: string | null;
}

export interface ReceiveReturnRequest {
  readonly warehouseLocation?: string | null;
  readonly notes?: string | null;
}

export interface ReceiveReturnResponse {
  readonly shipmentId: string;
  readonly subOrderId: string;
  readonly storeId: string;
  readonly status: string;
  readonly outcome: string;
  readonly returnReceivedAt: string | null;
}

export interface InspectReturnedItemRequest {
  readonly stockItemId: string;
  readonly quantity: number;
  readonly condition: InspectionCondition;
  readonly notes: string | null;
}

export interface InspectionResultDto {
  readonly inspectionResultId: string;
  readonly shipmentId: string;
  readonly subOrderId: string;
  readonly storeId: string;
  readonly status: string;
  readonly stockItemId: string | null;
  readonly skuId: string | null;
  readonly quantity: number | null;
  readonly condition: string | null;
  readonly notes: string | null;
  readonly receivedAt: string;
  readonly inspectedAt: string | null;
}

export interface DamagedStockItemDto {
  readonly damagedStockEntryId: string;
  readonly inspectionResultId: string;
  readonly stockItemId: string;
  readonly storeId: string;
  readonly skuId: string;
  readonly warehouseId: string;
  readonly subOrderId: string;
  readonly shipmentId: string;
  readonly quantity: number;
  readonly notes: string | null;
  readonly recordedByUserId: string;
  readonly recordedAt: string;
}

export interface GetDamagedStockResponse {
  readonly storeId: string;
  readonly items: readonly DamagedStockItemDto[];
}

export interface CancelOrderLineRequest {
  readonly reason: string;
}

export interface CancelOrderLineResponse {
  readonly subOrderId: string;
  readonly orderGroupId: string;
  readonly orderLineId: string;
  readonly storeId: string;
  readonly skuId: string;
  readonly quantity: number;
  readonly cancelledLineMinorUnits: number;
  readonly remainingSubtotalMinorUnits: number;
  readonly remainingTotalMinorUnits: number;
  readonly currencyCode: string;
  readonly subOrderStatus: string;
  readonly reason: string;
  readonly cancelledAt: string;
}

export interface InspectDraft {
  readonly stockItemId: string;
  readonly quantity: string;
  readonly condition: InspectionCondition;
  readonly notes: string;
}

export const EMPTY_INSPECT_DRAFT: InspectDraft = {
  stockItemId: '',
  quantity: '1',
  condition: 'Good',
  notes: '',
};

const THREE_DECIMAL_CURRENCIES = new Set(['BHD', 'JOD', 'KWD', 'OMR', 'TND']);

export function isSafePhotoUrl(raw: string | null | undefined): boolean {
  if (!raw) {
    return false;
  }
  const trimmed = raw.trim();
  if (trimmed.startsWith('/') && !trimmed.startsWith('//')) {
    return true;
  }
  try {
    const parsed = new URL(trimmed);
    return parsed.protocol === 'https:' || parsed.protocol === 'http:';
  } catch {
    return false;
  }
}

export function formatReturnMoney(
  minorUnits: number,
  currencyCode: string,
  locale: SupportedLocale,
): string {
  const code = currencyCode.toUpperCase();
  const decimals = THREE_DECIMAL_CURRENCIES.has(code) ? 3 : 2;
  const amount = minorUnits / 10 ** decimals;
  return new Intl.NumberFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    style: 'currency',
    currency: code,
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
  }).format(amount);
}
