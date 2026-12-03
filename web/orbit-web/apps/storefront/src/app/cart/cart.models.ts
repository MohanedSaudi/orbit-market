import { SupportedLocale } from '@orbit-web/shared/i18n';

export interface CartItemResponse {
  readonly cartItemId: string;
  readonly skuId: string;
  readonly storeId: string;
  readonly skuCode: string | null;
  readonly quantity: number;
  readonly unitPriceMinorUnits: number | null;
  readonly lineTotalMinorUnits: number | null;
  readonly taxRate: number | null;
  readonly currencyCode: string | null;
  readonly isPriceAvailable: boolean;
}

export interface CartResponse {
  readonly cartId: string | null;
  readonly isGuest: boolean;
  readonly status: string;
  readonly expiresAt: string | null;
  readonly pricedAt: string;
  readonly currencyCode: string | null;
  readonly subtotalMinorUnits: number;
  readonly items: readonly CartItemResponse[];
}

export interface AddCartItemRequest {
  readonly skuId: string;
  readonly storeId: string;
  readonly quantity: number;
}

export interface ChangeCartItemQuantityRequest {
  readonly quantity: number;
}

export interface VendorCartGroup {
  readonly storeId: string;
  readonly vendorIndex: number;
  readonly items: readonly CartItemResponse[];
  readonly totalQuantity: number;
  readonly subtotalMinorUnits: number;
  readonly currencyCode: string;
}

const THREE_DECIMAL_CURRENCIES = new Set(['BHD', 'JOD', 'KWD', 'OMR', 'TND']);

export function groupCartItemsByVendor(
  items: readonly CartItemResponse[],
  fallbackCurrency = 'EGP',
): readonly VendorCartGroup[] {
  const byStore = new Map<string, CartItemResponse[]>();

  for (const item of items) {
    const existing = byStore.get(item.storeId);
    if (existing) {
      existing.push(item);
    } else {
      byStore.set(item.storeId, [item]);
    }
  }

  let index = 0;
  const groups: VendorCartGroup[] = [];
  for (const [storeId, storeItems] of byStore) {
    index += 1;
    let totalQuantity = 0;
    let subtotalMinorUnits = 0;
    let currencyCode = fallbackCurrency;

    for (const item of storeItems) {
      totalQuantity += item.quantity;
      if (item.lineTotalMinorUnits !== null) {
        subtotalMinorUnits += item.lineTotalMinorUnits;
      }
      if (item.currencyCode) {
        currencyCode = item.currencyCode;
      }
    }

    groups.push({
      storeId,
      vendorIndex: index,
      items: storeItems,
      totalQuantity,
      subtotalMinorUnits,
      currencyCode,
    });
  }

  return groups;
}

export function formatOrderMoney(
  minorUnits: number | null,
  currencyCode: string | null | undefined,
  locale: SupportedLocale,
): string | null {
  if (minorUnits === null || !Number.isFinite(minorUnits)) {
    return null;
  }

  const normalized = (currencyCode || 'EGP').trim().toUpperCase();
  const decimals = THREE_DECIMAL_CURRENCIES.has(normalized) ? 3 : 2;
  const majorAmount = minorUnits / 10 ** decimals;

  return new Intl.NumberFormat(locale, {
    style: 'currency',
    currency: normalized,
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
    numberingSystem: 'latn',
  }).format(majorAmount);
}
