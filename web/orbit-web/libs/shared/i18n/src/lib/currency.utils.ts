import { SupportedLocale } from './locale.types';

export const THREE_DECIMAL_CURRENCIES: ReadonlySet<string> = new Set([
  'KWD',
  'BHD',
  'JOD',
  'OMR',
  'TND',
]);

export function getCurrencyMinorDecimals(currencyCode?: string | null): 2 | 3 {
  const code = (currencyCode || 'EGP').trim().toUpperCase();
  return THREE_DECIMAL_CURRENCIES.has(code) ? 3 : 2;
}

export function formatMinorCurrency(
  minorUnits: number,
  currencyCode: string | null | undefined,
  locale: SupportedLocale,
): string {
  const code = (currencyCode || 'EGP').trim().toUpperCase();
  const decimals = getCurrencyMinorDecimals(code);
  return new Intl.NumberFormat(locale === 'ar-EG' ? 'ar-EG' : 'en-US', {
    style: 'currency',
    currency: code,
    minimumFractionDigits: decimals,
    maximumFractionDigits: decimals,
    numberingSystem: 'latn',
  }).format(minorUnits / 10 ** decimals);
}

export function formatMinorDecimal(
  minorUnits: number,
  currencyCode?: string | null,
): string {
  const decimals = getCurrencyMinorDecimals(currencyCode);
  return (minorUnits / 10 ** decimals).toFixed(decimals);
}

export function parseMajorToMinorCurrency(
  raw: string,
  currencyCode?: string | null,
): number | null {
  const trimmed = raw.trim();
  if (!/^\d+(?:\.\d{1,3})?$/.test(trimmed)) {
    return null;
  }
  const decimals = getCurrencyMinorDecimals(currencyCode);
  const [wholePart, fracPart = ''] = trimmed.split('.');
  if (fracPart.length > decimals) {
    return null;
  }
  const minor =
    Number(wholePart) * 10 ** decimals + Number(fracPart.padEnd(decimals, '0'));
  return Number.isSafeInteger(minor) && minor > 0 ? minor : null;
}
