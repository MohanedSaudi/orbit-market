import { SupportedLocale } from '@orbit-web/shared/i18n';

export type VendorNavTranslationKey =
  | 'nav.label'
  | 'nav.onboarding'
  | 'nav.dashboard'
  | 'nav.catalog'
  | 'nav.inventoryPricing'
  | 'nav.orders'
  | 'nav.returns'
  | 'nav.payouts'
  | 'nav.promotions'
  | 'nav.tierPlan'
  | 'nav.ads';

export const VENDOR_NAV_TRANSLATIONS: Readonly<
  Record<SupportedLocale, Record<VendorNavTranslationKey, string>>
> = {
  'ar-EG': {
    'nav.label': 'التنقل في بوابة البائعين',
    'nav.onboarding': 'الانضمام',
    'nav.dashboard': 'لوحة المبيعات',
    'nav.catalog': 'الكتالوج',
    'nav.inventoryPricing': 'المخزون والأسعار',
    'nav.orders': 'الطلبات',
    'nav.returns': 'المرتجعات',
    'nav.payouts': 'المدفوعات',
    'nav.promotions': 'العروض',
    'nav.tierPlan': 'الأداء والباقة',
    'nav.ads': 'الإعلانات',
  },
  en: {
    'nav.label': 'Vendor portal navigation',
    'nav.onboarding': 'Onboarding',
    'nav.dashboard': 'Dashboard',
    'nav.catalog': 'Catalog',
    'nav.inventoryPricing': 'Inventory & Pricing',
    'nav.orders': 'Orders',
    'nav.returns': 'Returns',
    'nav.payouts': 'Payouts',
    'nav.promotions': 'Promotions',
    'nav.tierPlan': 'Tier & Plan',
    'nav.ads': 'Ads',
  },
};

export function translateVendorNav(
  locale: SupportedLocale,
  key: VendorNavTranslationKey,
): string {
  return VENDOR_NAV_TRANSLATIONS[locale][key];
}
