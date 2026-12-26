import { extractProblemDetails } from '@orbit-web/shared/data-access';
import { PricingTranslationKey } from '@orbit-web/shared/i18n';

const EGP_DECIMAL_PATTERN = /^\d+(\.\d{1,2})?$/;

export function formatMinorUnitsToEgp(minorUnits: number): string {
  return (minorUnits / 100).toFixed(2);
}

export function parseEgpToMinorUnits(raw: string): number | null {
  const trimmed = raw.trim();
  if (!trimmed) {
    return null;
  }
  if (!EGP_DECIMAL_PATTERN.test(trimmed)) {
    return Number.NaN;
  }
  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed < 0) {
    return Number.NaN;
  }
  return Math.round(parsed * 100);
}

export function parseSkuIds(raw: string): readonly string[] {
  return raw
    .split(/[\s,]+/)
    .map((item) => item.trim())
    .filter((item) => item.length > 0);
}

export function toIsoUtc(value: string): string {
  const trimmed = value.trim();
  if (!trimmed) {
    return '';
  }
  const parsed = new Date(trimmed);
  return Number.isNaN(parsed.getTime()) ? '' : parsed.toISOString();
}

export function toLocalDateTimeInput(iso: string): string {
  const parsed = new Date(iso);
  if (Number.isNaN(parsed.getTime())) {
    return '';
  }
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${parsed.getFullYear()}-${pad(parsed.getMonth() + 1)}-${pad(parsed.getDate())}T${pad(parsed.getHours())}:${pad(parsed.getMinutes())}`;
}

export function mapPricingProblemDetails(
  error: unknown,
  translate: (key: PricingTranslationKey) => string,
): string {
  const problem = extractProblemDetails(error);
  if (!problem) {
    return translate('promotions.errorGeneric');
  }

  switch (problem.code) {
    case 'Pricing.Promotion.PlatformSubsidyNotPermitted':
      return translate('promotions.errorPlatformSubsidyNotPermitted');
    case 'Pricing.Promotion.UnauthorizedSkuScope':
      return translate('promotions.errorUnauthorizedSkuScope');
    case 'Pricing.Campaign.WindowExceeded':
      return translate('promotions.errorCampaignWindowExceeded');
    default:
      return (
        problem.detail ?? problem.title ?? translate('promotions.errorGeneric')
      );
  }
}
