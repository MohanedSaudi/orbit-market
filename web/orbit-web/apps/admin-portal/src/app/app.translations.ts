import { SupportedLocale } from '@orbit-web/shared/i18n';

export type AdminNavTranslationKey =
  | 'nav.label'
  | 'nav.moderation'
  | 'nav.finance'
  | 'nav.support';

export const ADMIN_NAV_TRANSLATIONS: Readonly<
  Record<SupportedLocale, Record<AdminNavTranslationKey, string>>
> = {
  'ar-EG': {
    'nav.label': 'التنقل في لوحة الإدارة',
    'nav.moderation': 'المراجعة والاعتماد',
    'nav.finance': 'الرقابة المالية',
    'nav.support': 'دعم العملاء',
  },
  en: {
    'nav.label': 'Admin portal navigation',
    'nav.moderation': 'Moderation',
    'nav.finance': 'Finance',
    'nav.support': 'Support',
  },
};

export function translateAdminNav(
  locale: SupportedLocale,
  key: AdminNavTranslationKey,
): string {
  return ADMIN_NAV_TRANSLATIONS[locale][key];
}
