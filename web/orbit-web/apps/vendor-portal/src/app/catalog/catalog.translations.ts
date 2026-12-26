import { SupportedLocale } from '@orbit-web/shared/i18n';

export type CatalogTranslationKey =
  | 'catalog.editorTitle'
  | 'catalog.editorSubtitle'
  | 'catalog.storeIdLabel'
  | 'catalog.storeIdPlaceholder'
  | 'catalog.storeIdRequired'
  | 'catalog.statusLabel'
  | 'catalog.status.Draft'
  | 'catalog.status.Submitted'
  | 'catalog.status.Published'
  | 'catalog.status.Rejected'
  | 'catalog.status.Unpublished'
  | 'catalog.categoryLabel'
  | 'catalog.categoryPlaceholder'
  | 'catalog.titleArLabel'
  | 'catalog.titleEnLabel'
  | 'catalog.slugLabel'
  | 'catalog.brandLabel'
  | 'catalog.descriptionArLabel'
  | 'catalog.descriptionEnLabel'
  | 'catalog.attributesHeading'
  | 'catalog.attributesEmpty'
  | 'catalog.selectOption'
  | 'catalog.booleanTrue'
  | 'catalog.booleanFalse'
  | 'catalog.variantsHeading'
  | 'catalog.addVariant'
  | 'catalog.removeVariant'
  | 'catalog.variantSkuLabel'
  | 'catalog.variantTitleArLabel'
  | 'catalog.variantTitleEnLabel'
  | 'catalog.duplicateSkuError'
  | 'catalog.saveDraft'
  | 'catalog.submitProduct'
  | 'catalog.saving'
  | 'catalog.submitting'
  | 'catalog.savedNotice'
  | 'catalog.submittedNotice'
  | 'catalog.validationSummary'
  | 'catalog.genericError';

const CATALOG_TRANSLATIONS: Record<
  SupportedLocale,
  Record<CatalogTranslationKey, string>
> = {
  en: {
    'catalog.editorTitle': 'Product Draft & Variant Editor',
    'catalog.editorSubtitle':
      'Author bilingual product details, category attributes, and variants for moderation.',
    'catalog.storeIdLabel': 'Store ID',
    'catalog.storeIdPlaceholder': 'Enter your store ID (UUID)',
    'catalog.storeIdRequired':
      'Store ID is required before saving or submitting a new product.',
    'catalog.statusLabel': 'Status',
    'catalog.status.Draft': 'Draft',
    'catalog.status.Submitted': 'Submitted',
    'catalog.status.Published': 'Published',
    'catalog.status.Rejected': 'Rejected',
    'catalog.status.Unpublished': 'Unpublished',
    'catalog.categoryLabel': 'Category',
    'catalog.categoryPlaceholder': 'Select a category',
    'catalog.titleArLabel': 'Product Title (Arabic)',
    'catalog.titleEnLabel': 'Product Title (English)',
    'catalog.slugLabel': 'URL Slug',
    'catalog.brandLabel': 'Brand',
    'catalog.descriptionArLabel': 'Description (Arabic)',
    'catalog.descriptionEnLabel': 'Description (English)',
    'catalog.attributesHeading': 'Category Attributes',
    'catalog.attributesEmpty':
      'Select a category to load its attribute fields.',
    'catalog.selectOption': 'Choose...',
    'catalog.booleanTrue': 'Yes',
    'catalog.booleanFalse': 'No',
    'catalog.variantsHeading': 'Variants & SKUs',
    'catalog.addVariant': 'Add Variant',
    'catalog.removeVariant': 'Remove',
    'catalog.variantSkuLabel': 'SKU',
    'catalog.variantTitleArLabel': 'Variant Title (Arabic)',
    'catalog.variantTitleEnLabel': 'Variant Title (English)',
    'catalog.duplicateSkuError': 'SKU must be unique across all variants.',
    'catalog.saveDraft': 'Save Draft',
    'catalog.submitProduct': 'Submit for Review',
    'catalog.saving': 'Saving...',
    'catalog.submitting': 'Submitting...',
    'catalog.savedNotice': 'Draft saved successfully.',
    'catalog.submittedNotice': 'Product submitted for moderation.',
    'catalog.validationSummary':
      'Please resolve the highlighted validation errors.',
    'catalog.genericError': 'Unable to complete the catalog request.',
  },
  'ar-EG': {
    'catalog.editorTitle': 'محرر مسودة المنتج والمتغيرات',
    'catalog.editorSubtitle':
      'أدخل بيانات المنتج ثنائية اللغة وسمات الفئة والمتغيرات لإرسالها للمراجعة.',
    'catalog.storeIdLabel': 'معرّف المتجر',
    'catalog.storeIdPlaceholder': 'أدخل معرّف المتجر (UUID)',
    'catalog.storeIdRequired': 'معرّف المتجر مطلوب قبل حفظ أو إرسال منتج جديد.',
    'catalog.statusLabel': 'الحالة',
    'catalog.status.Draft': 'مسودة',
    'catalog.status.Submitted': 'قيد المراجعة',
    'catalog.status.Published': 'منشور',
    'catalog.status.Rejected': 'مرفوض',
    'catalog.status.Unpublished': 'غير منشور',
    'catalog.categoryLabel': 'الفئة',
    'catalog.categoryPlaceholder': 'اختر فئة',
    'catalog.titleArLabel': 'اسم المنتج (بالعربية)',
    'catalog.titleEnLabel': 'اسم المنتج (بالإنجليزية)',
    'catalog.slugLabel': 'الرابط المختصر (Slug)',
    'catalog.brandLabel': 'العلامة التجارية',
    'catalog.descriptionArLabel': 'الوصف (بالعربية)',
    'catalog.descriptionEnLabel': 'الوصف (بالإنجليزية)',
    'catalog.attributesHeading': 'سمات الفئة',
    'catalog.attributesEmpty': 'اختر فئة لتحميل حقول السمات الخاصة بها.',
    'catalog.selectOption': 'اختر...',
    'catalog.booleanTrue': 'نعم',
    'catalog.booleanFalse': 'لا',
    'catalog.variantsHeading': 'المتغيرات ورموز التخزين (SKU)',
    'catalog.addVariant': 'إضافة متغير',
    'catalog.removeVariant': 'حذف',
    'catalog.variantSkuLabel': 'رمز التخزين (SKU)',
    'catalog.variantTitleArLabel': 'اسم المتغير (بالعربية)',
    'catalog.variantTitleEnLabel': 'اسم المتغير (بالإنجليزية)',
    'catalog.duplicateSkuError':
      'يجب أن يكون رمز التخزين (SKU) فريداً لكل متغير.',
    'catalog.saveDraft': 'حفظ المسودة',
    'catalog.submitProduct': 'إرسال للمراجعة',
    'catalog.saving': 'جارٍ الحفظ...',
    'catalog.submitting': 'جارٍ الإرسال...',
    'catalog.savedNotice': 'تم حفظ المسودة بنجاح.',
    'catalog.submittedNotice': 'تم إرسال المنتج للمراجعة.',
    'catalog.validationSummary': 'يرجى تصحيح أخطاء التحقق الموضحة أدناه.',
    'catalog.genericError': 'تعذر إتمام الطلب في الكتالوج.',
  },
};

export function translateCatalog(
  locale: SupportedLocale,
  key: CatalogTranslationKey,
): string {
  return CATALOG_TRANSLATIONS[locale][key];
}
