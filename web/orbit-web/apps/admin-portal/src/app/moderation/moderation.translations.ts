import { SupportedLocale } from '@orbit-web/shared/i18n';

export type ModerationTranslationKey =
  | 'moderation.title'
  | 'moderation.subtitle'
  | 'moderation.vendorsHeading'
  | 'moderation.vendorsRefresh'
  | 'moderation.vendorsLoading'
  | 'moderation.vendorsEmpty'
  | 'moderation.vendorsLoadError'
  | 'moderation.applicantLabel'
  | 'moderation.documentsCountLabel'
  | 'moderation.submittedAtLabel'
  | 'moderation.approveAction'
  | 'moderation.rejectAction'
  | 'moderation.rejectReasonLabel'
  | 'moderation.rejectReasonPlaceholder'
  | 'moderation.rejectReasonRequired'
  | 'moderation.vendorApprovedSuccess'
  | 'moderation.vendorRejectedSuccess'
  | 'moderation.vendorActionError'
  | 'moderation.productsHeading'
  | 'moderation.storeIdLabel'
  | 'moderation.storeIdPlaceholder'
  | 'moderation.loadProductsAction'
  | 'moderation.productsLoading'
  | 'moderation.productsEmpty'
  | 'moderation.productsPrompt'
  | 'moderation.productsLoadError'
  | 'moderation.productSlugLabel'
  | 'moderation.productVariantsLabel'
  | 'moderation.productApprovedSuccess'
  | 'moderation.productRejectedSuccess'
  | 'moderation.productActionError';

export const MODERATION_TRANSLATIONS: Record<
  SupportedLocale,
  Record<ModerationTranslationKey, string>
> = {
  en: {
    'moderation.title': 'Moderation Queues',
    'moderation.subtitle':
      'Review pending vendor onboarding applications and submitted catalog products.',
    'moderation.vendorsHeading': 'Pending Vendor Applications',
    'moderation.vendorsRefresh': 'Refresh Queue',
    'moderation.vendorsLoading': 'Loading pending vendor applications...',
    'moderation.vendorsEmpty': 'No pending vendor applications.',
    'moderation.vendorsLoadError':
      'Could not load pending vendor applications. Please try again.',
    'moderation.applicantLabel': 'Applicant User',
    'moderation.documentsCountLabel': 'Documents',
    'moderation.submittedAtLabel': 'Submitted',
    'moderation.approveAction': 'Approve',
    'moderation.rejectAction': 'Reject',
    'moderation.rejectReasonLabel': 'Rejection Reason',
    'moderation.rejectReasonPlaceholder': 'Explain why this is rejected...',
    'moderation.rejectReasonRequired':
      'A rejection reason is required before rejecting.',
    'moderation.vendorApprovedSuccess': 'Application approved. Store ID:',
    'moderation.vendorRejectedSuccess': 'Application rejected.',
    'moderation.vendorActionError':
      'Failed to process vendor moderation decision.',
    'moderation.productsHeading': 'Submitted Product Moderation',
    'moderation.storeIdLabel': 'Store ID',
    'moderation.storeIdPlaceholder': 'Enter Store GUID to inspect...',
    'moderation.loadProductsAction': 'Load Submitted Products',
    'moderation.productsLoading': 'Loading submitted products...',
    'moderation.productsEmpty': 'No submitted products for this store.',
    'moderation.productsPrompt':
      'Enter or select a Store ID to review submitted products.',
    'moderation.productsLoadError':
      'Could not load submitted products for this store.',
    'moderation.productSlugLabel': 'Slug',
    'moderation.productVariantsLabel': 'Variants',
    'moderation.productApprovedSuccess': 'Product approved and published.',
    'moderation.productRejectedSuccess': 'Product rejected.',
    'moderation.productActionError':
      'Failed to process product moderation decision.',
  },
  'ar-EG': {
    'moderation.title': 'قوائم المراجعة والاعتماد',
    'moderation.subtitle':
      'مراجعة طلبات انضمام البائعين المعلقة والمنتجات المقدمة للنشر.',
    'moderation.vendorsHeading': 'طلبات البائعين المعلقة',
    'moderation.vendorsRefresh': 'تحديث القائمة',
    'moderation.vendorsLoading': 'جاري تحميل طلبات البائعين...',
    'moderation.vendorsEmpty': 'لا توجد طلبات بائعين معلقة حالياً.',
    'moderation.vendorsLoadError':
      'تعذر تحميل طلبات البائعين. يرجى المحاولة مرة أخرى.',
    'moderation.applicantLabel': 'مقدم الطلب',
    'moderation.documentsCountLabel': 'المستندات',
    'moderation.submittedAtLabel': 'تاريخ التقديم',
    'moderation.approveAction': 'موافقة',
    'moderation.rejectAction': 'رفض',
    'moderation.rejectReasonLabel': 'سبب الرفض',
    'moderation.rejectReasonPlaceholder': 'اكتب سبب الرفض بوضوح...',
    'moderation.rejectReasonRequired': 'يجب إدخال سبب الرفض قبل المتابعة.',
    'moderation.vendorApprovedSuccess': 'تمت الموافقة على الطلب. رقم المتجر:',
    'moderation.vendorRejectedSuccess': 'تم رفض الطلب.',
    'moderation.vendorActionError': 'تعذر تنفيذ قرار مراجعة البائع.',
    'moderation.productsHeading': 'مراجعة المنتجات المقدمة',
    'moderation.storeIdLabel': 'معرف المتجر',
    'moderation.storeIdPlaceholder': 'أدخل معرف المتجر...',
    'moderation.loadProductsAction': 'تحميل المنتجات المقدمة',
    'moderation.productsLoading': 'جاري تحميل المنتجات...',
    'moderation.productsEmpty': 'لا توجد منتجات مقدمة لهذا المتجر.',
    'moderation.productsPrompt':
      'أدخل أو اختر معرف المتجر لمراجعة المنتجات المقدمة.',
    'moderation.productsLoadError': 'تعذر تحميل المنتجات المقدمة لهذا المتجر.',
    'moderation.productSlugLabel': 'المعرف المختصر',
    'moderation.productVariantsLabel': 'المتغيرات',
    'moderation.productApprovedSuccess': 'تمت الموافقة على المنتج ونشره.',
    'moderation.productRejectedSuccess': 'تم رفض المنتج.',
    'moderation.productActionError': 'تعذر تنفيذ قرار مراجعة المنتج.',
  },
};

export function translateModeration(
  locale: SupportedLocale,
  key: ModerationTranslationKey,
): string {
  return MODERATION_TRANSLATIONS[locale][key];
}
