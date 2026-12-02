import {
  CategoryTreeNodeDto,
  LocalizedTextDto,
  ProblemDetailsResponse,
  ProductMediaDto,
} from '@orbit-web/shared/data-access';
import { SupportedLocale } from '@orbit-web/shared/i18n';

export type ListingSortOption =
  | ''
  | 'relevance'
  | 'newest'
  | 'price_asc'
  | 'price_desc'
  | 'rating_desc';

export interface SearchListingsParams {
  readonly q?: string;
  readonly categoryId?: string;
  readonly brand?: string;
  readonly minPriceMinor?: number;
  readonly maxPriceMinor?: number;
  readonly minRating?: number;
  readonly sortBy?: ListingSortOption;
  readonly cursor?: string | null;
  readonly pageSize?: number;
}

export interface ListingSummaryDto {
  readonly productId: string;
  readonly storeId: string;
  readonly storeName: string | null;
  readonly storeNameAr: string | null;
  readonly categoryId: string;
  readonly title: LocalizedTextDto;
  readonly slug: string;
  readonly brand: string | null;
  readonly minPriceMinor: number | null;
  readonly currency: string;
  readonly ratingAverage: number;
  readonly ratingCount: number;
  readonly primaryImageStorageKey: string | null;
  readonly publishedAt: string | null;
}

export interface SearchListingsResponse {
  readonly items: readonly ListingSummaryDto[];
  readonly nextCursor: string | null;
  readonly hasMore: boolean;
  readonly appliedSort: string;
}

export interface ListingVariantDetailsDto {
  readonly variantId: string;
  readonly sku: string;
  readonly title: LocalizedTextDto;
  readonly attributes: Readonly<Record<string, string>>;
  readonly displayPriceMinor: number | null;
  readonly currency: string;
  readonly availableQuantity: number;
  readonly inStock: boolean;
  readonly isActive: boolean;
}

export interface ListingDetailsDto {
  readonly listingId: string;
  readonly storeId: string;
  readonly storeName: string | null;
  readonly storeNameAr: string | null;
  readonly categoryId: string;
  readonly categoryName: LocalizedTextDto;
  readonly categorySlug: string;
  readonly title: LocalizedTextDto;
  readonly description: LocalizedTextDto | null;
  readonly slug: string;
  readonly brand: string | null;
  readonly minPriceMinor: number | null;
  readonly currency: string;
  readonly inStock: boolean;
  readonly totalAvailableQuantity: number;
  readonly ratingAverage: number;
  readonly ratingCount: number;
  readonly publishedAt: string | null;
  readonly attributes: Readonly<Record<string, string>>;
  readonly variants: readonly ListingVariantDetailsDto[];
  readonly media: readonly ProductMediaDto[];
}

export interface GetListingDetailsResponse {
  readonly listing: ListingDetailsDto;
}

export interface FlatCategoryOption {
  readonly id: string;
  readonly label: string;
}

const THREE_DECIMAL_CURRENCIES = new Set(['BHD', 'JOD', 'KWD', 'OMR', 'TND']);

export function currencyMinorExponent(currency: string): number {
  return THREE_DECIMAL_CURRENCIES.has(currency.trim().toUpperCase()) ? 3 : 2;
}

export function pickLocalizedText(
  text: LocalizedTextDto | null | undefined,
  locale: SupportedLocale,
): string {
  if (!text) {
    return '';
  }

  return locale === 'ar-EG' ? text.ar || text.en : text.en || text.ar;
}

export function pickStoreName(
  storeName: string | null,
  storeNameAr: string | null,
  locale: SupportedLocale,
): string {
  return locale === 'ar-EG'
    ? storeNameAr || storeName || ''
    : storeName || storeNameAr || '';
}

export function formatMinorPrice(
  amountMinor: number | null,
  currency: string,
  locale: SupportedLocale,
): string | null {
  if (amountMinor === null || !Number.isFinite(amountMinor)) {
    return null;
  }

  const normalizedCurrency = currency.trim().toUpperCase() || 'EGP';
  const decimals = currencyMinorExponent(normalizedCurrency);
  const majorAmount = amountMinor / 10 ** decimals;

  return new Intl.NumberFormat(locale, {
    style: 'currency',
    currency: normalizedCurrency,
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
    numberingSystem: 'latn',
  }).format(majorAmount);
}

export function parseMajorPriceToMinor(
  raw: string,
  currency = 'EGP',
): number | null {
  const trimmed = raw.trim();
  if (!trimmed) {
    return null;
  }

  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed < 0) {
    return Number.NaN;
  }

  const factor = 10 ** currencyMinorExponent(currency);
  return Math.round(parsed * factor);
}

export function flattenCategoryTree(
  nodes: readonly CategoryTreeNodeDto[],
  locale: SupportedLocale,
  depth = 0,
): FlatCategoryOption[] {
  const result: FlatCategoryOption[] = [];
  const prefix = depth > 0 ? `${'— '.repeat(depth)}` : '';

  for (const node of nodes) {
    if (!node.isActive) {
      continue;
    }

    result.push({
      id: node.id,
      label: `${prefix}${pickLocalizedText(node.name, locale)}`,
    });

    if (node.children.length > 0) {
      result.push(...flattenCategoryTree(node.children, locale, depth + 1));
    }
  }

  return result;
}

export function flattenProblemErrors(
  problem: ProblemDetailsResponse | null,
): readonly string[] {
  if (!problem?.errors) {
    return [];
  }

  return Object.values(problem.errors).flat();
}
