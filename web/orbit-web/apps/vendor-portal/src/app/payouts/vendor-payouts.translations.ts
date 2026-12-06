import { SupportedLocale } from '@orbit-web/shared/i18n';

export type VendorPayoutsTranslationKey =
  | 'payouts.title'
  | 'payouts.subtitle'
  | 'payouts.backToDashboard'
  | 'payouts.storeIdLabel'
  | 'payouts.accountHolderLabel'
  | 'payouts.bankNameLabel'
  | 'payouts.ibanLabel'
  | 'payouts.swiftBicLabel'
  | 'payouts.currencyLabel'
  | 'payouts.saveAction'
  | 'payouts.savingAction'
  | 'payouts.stepUpNotice'
  | 'payouts.stepUpAction'
  | 'payouts.savedHeading'
  | 'payouts.maskedIbanLabel'
  | 'payouts.coolingOffBadge'
  | 'payouts.coolingOffUntilLabel'
  | 'payouts.coolingOffNote'
  | 'payouts.payoutReadyBadge'
  | 'payouts.validationError'
  | 'payouts.errorFallback';

const TRANSLATIONS: Record<
  SupportedLocale,
  Record<VendorPayoutsTranslationKey, string>
> = {
  'ar-EG': {
    'payouts.title': 'تفاصيل الحساب البنكي للتحويلات',
    'payouts.subtitle':
      'تعديل الحساب البنكي يتطلب التحقق الثنائي (MFA) ويفعّل فترة تهدئة لمدة 72 ساعة.',
    'payouts.backToDashboard': 'العودة إلى لوحة المبيعات',
    'payouts.storeIdLabel': 'معرّف المتجر (UUID)',
    'payouts.accountHolderLabel': 'اسم صاحب الحساب',
    'payouts.bankNameLabel': 'اسم البنك',
    'payouts.ibanLabel': 'رقم الآيبان (IBAN)',
    'payouts.swiftBicLabel': 'رمز SWIFT / BIC (اختياري)',
    'payouts.currencyLabel': 'عملة الحساب',
    'payouts.saveAction': 'حفظ بيانات البنك',
    'payouts.savingAction': 'جارٍ الحفظ...',
    'payouts.stepUpNotice':
      'مطلوب تحقق ثنائي إضافي (MFA) قبل تعديل الحساب البنكي. جارٍ إعادة التوجيه لإتمام التحقق...',
    'payouts.stepUpAction': 'إتمام التحقق الثنائي الآن',
    'payouts.savedHeading': 'تم تحديث الحساب البنكي بنجاح',
    'payouts.maskedIbanLabel': 'رقم الآيبان المقنّع',
    'payouts.coolingOffBadge': 'فترة التهدئة نشطة',
    'payouts.coolingOffUntilLabel': 'تنتهي فترة التهدئة في (UTC)',
    'payouts.coolingOffNote':
      'تُعلَّق التحويلات تلقائيًا حتى انتهاء فترة التهدئة الأمنية.',
    'payouts.payoutReadyBadge': 'جاهز للتحويل',
    'payouts.validationError':
      'يرجى إدخال معرّف متجر صحيح واسم صاحب الحساب والبنك ورقم IBAN صالح.',
    'payouts.errorFallback': 'تعذر حفظ بيانات الحساب البنكي.',
  },
  en: {
    'payouts.title': 'Payout Bank Details',
    'payouts.subtitle':
      'Changing payout bank details requires recent MFA verification and activates a 72-hour cooling-off period.',
    'payouts.backToDashboard': 'Back to dashboard',
    'payouts.storeIdLabel': 'Store ID (UUID)',
    'payouts.accountHolderLabel': 'Account holder name',
    'payouts.bankNameLabel': 'Bank name',
    'payouts.ibanLabel': 'IBAN',
    'payouts.swiftBicLabel': 'SWIFT / BIC (optional)',
    'payouts.currencyLabel': 'Account currency',
    'payouts.saveAction': 'Save bank details',
    'payouts.savingAction': 'Saving...',
    'payouts.stepUpNotice':
      'Recent MFA verification is required to change bank details. Redirecting to complete step-up authentication...',
    'payouts.stepUpAction': 'Verify with MFA now',
    'payouts.savedHeading': 'Bank details updated',
    'payouts.maskedIbanLabel': 'Masked IBAN',
    'payouts.coolingOffBadge': 'Cooling-off active',
    'payouts.coolingOffUntilLabel': 'Cooling-off until (UTC)',
    'payouts.coolingOffNote':
      'Payouts are paused until the security cooling-off window ends.',
    'payouts.payoutReadyBadge': 'Payouts enabled',
    'payouts.validationError':
      'Enter a valid store UUID, account holder, bank name, and IBAN (15–34 characters).',
    'payouts.errorFallback': 'Unable to save bank details.',
  },
};

export function translateVendorPayouts(
  locale: SupportedLocale,
  key: VendorPayoutsTranslationKey,
): string {
  return TRANSLATIONS[locale][key];
}
