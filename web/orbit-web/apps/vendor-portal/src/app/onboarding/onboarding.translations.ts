import { SupportedLocale } from '@orbit-web/shared/i18n';
import { VendorDocumentType } from '@orbit-web/shared/data-access';

export type OnboardingTranslationKey =
  | 'onboarding.title'
  | 'onboarding.subtitle'
  | 'onboarding.businessNameLabel'
  | 'onboarding.businessNamePlaceholder'
  | 'onboarding.businessNameArLabel'
  | 'onboarding.businessNameArPlaceholder'
  | 'onboarding.documentsHeading'
  | 'onboarding.documentsHint'
  | 'onboarding.uploadFileAction'
  | 'onboarding.replaceFileAction'
  | 'onboarding.removeFileAction'
  | 'onboarding.noFileSelected'
  | 'onboarding.submitAction'
  | 'onboarding.submittingAction'
  | 'onboarding.statusHeading'
  | 'onboarding.statusPending'
  | 'onboarding.applicationIdLabel'
  | 'onboarding.submittedNotice'
  | 'onboarding.submitNewAction'
  | 'onboarding.validationSummary'
  | 'onboarding.genericError'
  | 'onboarding.doc.CommercialRegistration'
  | 'onboarding.doc.TaxCard'
  | 'onboarding.doc.NationalId'
  | 'onboarding.doc.BankAccountProof';

export const ONBOARDING_TRANSLATIONS: Record<
  SupportedLocale,
  Record<OnboardingTranslationKey, string>
> = {
  'ar-EG': {
    'onboarding.title': 'طلب انضمام بائع جديد',
    'onboarding.subtitle':
      'أدخل بيانات نشاطك التجاري وأرفق المستندات الإلزامية لمراجعتها وتفعيل متجرك.',
    'onboarding.businessNameLabel': 'اسم النشاط التجاري (بالإنجليزية)',
    'onboarding.businessNamePlaceholder': 'مثال: Cairo Crafts',
    'onboarding.businessNameArLabel': 'اسم النشاط التجاري (بالعربية - اختياري)',
    'onboarding.businessNameArPlaceholder': 'مثال: حرف القاهرة',
    'onboarding.documentsHeading': 'المستندات الإلزامية',
    'onboarding.documentsHint':
      'يرجى إرفاق ملف بصيغة PDF أو صورة واضحة لكل مستند مطلوب.',
    'onboarding.uploadFileAction': 'اختيار ملف',
    'onboarding.replaceFileAction': 'تغيير الملف',
    'onboarding.removeFileAction': 'إزالة',
    'onboarding.noFileSelected': 'لم يتم اختيار ملف بعد',
    'onboarding.submitAction': 'إرسال طلب الانضمام',
    'onboarding.submittingAction': 'جاري إرسال الطلب...',
    'onboarding.statusHeading': 'حالة الطلب',
    'onboarding.statusPending': 'قيد المراجعة (Pending)',
    'onboarding.applicationIdLabel': 'رقم الطلب',
    'onboarding.submittedNotice':
      'تم استلام طلبك بنجاح وهو الآن قيد المراجعة من فريق أوربت.',
    'onboarding.submitNewAction': 'تقديم طلب جديد',
    'onboarding.validationSummary':
      'يرجى مراجعة الأخطاء الموضحة أدناه قبل إعادة الإرسال.',
    'onboarding.genericError':
      'تعذر إرسال الطلب حالياً. يرجى المحاولة مرة أخرى.',
    'onboarding.doc.CommercialRegistration': 'السجل التجاري',
    'onboarding.doc.TaxCard': 'البطاقة الضريبية',
    'onboarding.doc.NationalId': 'بطاقة الرقم القومي للمفوض',
    'onboarding.doc.BankAccountProof': 'إثبات الحساب البنكي',
  },
  en: {
    'onboarding.title': 'Vendor Onboarding Application',
    'onboarding.subtitle':
      'Provide your business details and upload mandatory verification documents to activate your store.',
    'onboarding.businessNameLabel': 'Business Name (English)',
    'onboarding.businessNamePlaceholder': 'e.g. Cairo Crafts',
    'onboarding.businessNameArLabel': 'Business Name (Arabic - Optional)',
    'onboarding.businessNameArPlaceholder': 'e.g. حرف القاهرة',
    'onboarding.documentsHeading': 'Mandatory Business Documents',
    'onboarding.documentsHint':
      'Attach a clear PDF or image file for each required verification document.',
    'onboarding.uploadFileAction': 'Choose file',
    'onboarding.replaceFileAction': 'Replace file',
    'onboarding.removeFileAction': 'Remove',
    'onboarding.noFileSelected': 'No file selected',
    'onboarding.submitAction': 'Submit Application',
    'onboarding.submittingAction': 'Submitting application...',
    'onboarding.statusHeading': 'Application Status',
    'onboarding.statusPending': 'Pending',
    'onboarding.applicationIdLabel': 'Application ID',
    'onboarding.submittedNotice':
      'Your application has been received and is now pending review by Orbit.',
    'onboarding.submitNewAction': 'Submit another application',
    'onboarding.validationSummary':
      'Please resolve the highlighted errors below and try again.',
    'onboarding.genericError':
      'Unable to submit your application right now. Please try again.',
    'onboarding.doc.CommercialRegistration': 'Commercial Registration',
    'onboarding.doc.TaxCard': 'Tax Card',
    'onboarding.doc.NationalId': 'National ID',
    'onboarding.doc.BankAccountProof': 'Bank Account Proof',
  },
};

export function documentLabelKey(
  docType: VendorDocumentType,
): OnboardingTranslationKey {
  return `onboarding.doc.${docType}`;
}

export function translateOnboarding(
  locale: SupportedLocale,
  key: OnboardingTranslationKey,
): string {
  return ONBOARDING_TRANSLATIONS[locale][key];
}
