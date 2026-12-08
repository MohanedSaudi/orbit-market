import { SupportedLocale } from './locale.types';
import {
  PRICING_TRANSLATIONS,
  PricingTranslationKey,
} from './pricing.translations';

export type TranslationKey =
  | 'app.brand'
  | 'app.switchLanguage'
  | 'app.currentLocale'
  | 'storefront.title'
  | 'storefront.subtitle'
  | 'vendor.title'
  | 'vendor.subtitle'
  | 'admin.title'
  | 'admin.subtitle'
  | PricingTranslationKey;

export const TRANSLATIONS: Record<
  SupportedLocale,
  Record<TranslationKey, string>
> = {
  'ar-EG': {
    'app.brand': 'أوربت ماركت',
    'app.switchLanguage': 'English',
    'app.currentLocale': 'العربية (مصر)',
    'storefront.title': 'متجر أوربت',
    'storefront.subtitle': 'تسوق من بائعين موثوقين بضمان الحماية الكاملة.',
    'vendor.title': 'بوابة البائعين',
    'vendor.subtitle': 'أدر متجرك ومنتجاتك والطلبات والمدفوعات من مكان واحد.',
    'admin.title': 'لوحة الإدارة',
    'admin.subtitle': 'إدارة السوق والموافقات والعمليات المالية.',
    ...PRICING_TRANSLATIONS['ar-EG'],
  },
  en: {
    'app.brand': 'Orbit Market',
    'app.switchLanguage': 'العربية',
    'app.currentLocale': 'English',
    'storefront.title': 'Orbit Storefront',
    'storefront.subtitle': 'Shop from verified vendors with escrow protection.',
    'vendor.title': 'Vendor Portal',
    'vendor.subtitle':
      'Manage your store, catalog, orders, and payouts in one place.',
    'admin.title': 'Admin Portal',
    'admin.subtitle': 'Marketplace governance, approvals, and operations.',
    ...PRICING_TRANSLATIONS.en,
  },
};
