import { SupportedLocale } from '@orbit-web/shared/i18n';

const IMPERSONATION_TRANSLATIONS = {
  en: {
    'imp.title': 'Buyer Impersonation',
    'imp.subtitle':
      'Start a time-boxed, audited dual-identity session to assist a buyer.',
    'imp.targetIdLabel': 'Target buyer user ID (UUID)',
    'imp.targetIdPlaceholder': 'e.g. 0195f1a2-0000-7000-8000-0000000000b1',
    'imp.launchBtn': 'Start Impersonation',
    'imp.invalidUuid': 'Enter a valid buyer UUID before continuing.',
    'imp.dialogTitle': 'Confirm Buyer Impersonation',
    'imp.dialogGuidance':
      'All actions during this session are recorded in the immutable audit stream. Sensitive mutations remain blocked.',
    'imp.reasonLabel': 'Support reason (required)',
    'imp.reasonPlaceholder': 'Describe the ticket or investigation reason...',
    'imp.reasonRequired': 'A non-empty reason is required.',
    'imp.reasonTooLong': 'Reason cannot exceed 500 characters.',
    'imp.durationLabel': 'Duration (minutes, 1–30)',
    'imp.invalidDuration': 'Duration must be between 1 and 30 minutes.',
    'imp.cancelBtn': 'Cancel',
    'imp.confirmBtn': 'Confirm & Start',
    'imp.starting': 'Starting...',
    'imp.activeCardTitle': 'Active Impersonation Session',
    'imp.bannerBadge': 'Impersonating Buyer',
    'imp.buyerLabel': 'Buyer',
    'imp.actorLabel': 'Acting Support',
    'imp.reasonBadge': 'Reason',
    'imp.expiresLabel': 'Expires',
    'imp.exitBtn': 'Exit Impersonation',
    'imp.exiting': 'Exiting...',
    'imp.startError': 'Unable to start impersonation session.',
    'imp.stopError': 'Unable to exit impersonation session.',
  },
  'ar-EG': {
    'imp.title': 'انتحال صفة المشتري',
    'imp.subtitle':
      'بدء جلسة هوية مزدوجة محددة المدة وخاضعة للتدقيق لمساعدة المشتري.',
    'imp.targetIdLabel': 'معرّف المشتري (UUID)',
    'imp.targetIdPlaceholder': 'مثال: 0195f1a2-0000-7000-8000-0000000000b1',
    'imp.launchBtn': 'بدء انتحال الصفة',
    'imp.invalidUuid': 'يرجى إدخال معرّف UUID صالح للمشتري قبل المتابعة.',
    'imp.dialogTitle': 'تأكيد انتحال صفة المشتري',
    'imp.dialogGuidance':
      'يتم تسجيل جميع الإجراءات خلال هذه الجلسة في سجل التدقيق غير القابل للتعديل. تظل العمليات الحساسة محظورة.',
    'imp.reasonLabel': 'سبب الدعم (إلزامي)',
    'imp.reasonPlaceholder': 'اكتب رقم التذكرة أو سبب المراجعة...',
    'imp.reasonRequired': 'يجب إدخال سبب واضح غير فارغ.',
    'imp.reasonTooLong': 'لا يمكن أن يتجاوز السبب 500 حرف.',
    'imp.durationLabel': 'المدة (بالدقائق، 1–30)',
    'imp.invalidDuration': 'يجب أن تكون المدة بين 1 و30 دقيقة.',
    'imp.cancelBtn': 'إلغاء',
    'imp.confirmBtn': 'تأكيد وبدء',
    'imp.starting': 'جارٍ البدء...',
    'imp.activeCardTitle': 'جلسة انتحال صفة نشطة',
    'imp.bannerBadge': 'تصفح بصفة مشتري',
    'imp.buyerLabel': 'المشتري',
    'imp.actorLabel': 'موظف الدعم',
    'imp.reasonBadge': 'السبب',
    'imp.expiresLabel': 'تنتهي في',
    'imp.exitBtn': 'إنهاء انتحال الصفة',
    'imp.exiting': 'جارٍ الإنهاء...',
    'imp.startError': 'تعذر بدء جلسة انتحال الصفة.',
    'imp.stopError': 'تعذر إنهاء جلسة انتحال الصفة.',
  },
} as const;

export type ImpersonationTranslationKey =
  keyof (typeof IMPERSONATION_TRANSLATIONS)['en'];

export function translateImpersonation(
  locale: SupportedLocale,
  key: ImpersonationTranslationKey,
): string {
  return IMPERSONATION_TRANSLATIONS[locale][key];
}
