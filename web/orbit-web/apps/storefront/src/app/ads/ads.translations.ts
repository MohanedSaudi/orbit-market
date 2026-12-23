import { SupportedLocale } from '@orbit-web/shared/i18n';

export interface AdsCopy {
  readonly sponsoredLabel: string;
  readonly sponsoredAriaLabel: string;
  readonly bannerSectionLabel: string;
  readonly bannerAriaLabel: string;
  readonly bannerLinkFallback: string;
}

export const ADS_TRANSLATIONS: Readonly<Record<SupportedLocale, AdsCopy>> = {
  en: {
    sponsoredLabel: 'Sponsored',
    sponsoredAriaLabel: 'Sponsored listing — paid advertisement',
    bannerSectionLabel: 'Sponsored banners',
    bannerAriaLabel: 'Sponsored banner',
    bannerLinkFallback: 'View sponsored offer',
  },
  'ar-EG': {
    sponsoredLabel: 'إعلان ممول',
    sponsoredAriaLabel: 'منتج مُموَّل — إعلان مدفوع',
    bannerSectionLabel: 'إعلانات ممولة',
    bannerAriaLabel: 'إعلان ممول',
    bannerLinkFallback: 'عرض العرض الممول',
  },
};
