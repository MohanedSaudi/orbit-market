export type SupportedLocale = 'ar-EG' | 'en';
export type TextDirection = 'rtl' | 'ltr';

export const DEFAULT_LOCALE: SupportedLocale = 'ar-EG';

export function directionForLocale(locale: SupportedLocale): TextDirection {
  return locale === 'ar-EG' ? 'rtl' : 'ltr';
}
