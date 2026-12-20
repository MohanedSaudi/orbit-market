import { SupportedLocale } from '@orbit-web/shared/i18n';

export type ReviewsTranslationKey =
  | 'reviews.title'
  | 'reviews.summaryTitle'
  | 'reviews.totalReviews'
  | 'reviews.noReviews'
  | 'reviews.loading'
  | 'reviews.loadError'
  | 'reviews.formTitle'
  | 'reviews.orderLineId'
  | 'reviews.rating'
  | 'reviews.titleField'
  | 'reviews.bodyField'
  | 'reviews.authorName'
  | 'reviews.submit'
  | 'reviews.submitting'
  | 'reviews.submitSuccess'
  | 'reviews.submitError'
  | 'reviews.validationOrderLine'
  | 'reviews.validationRating'
  | 'reviews.validationBody'
  | 'reviews.anonymous'
  | 'reviews.prevPage'
  | 'reviews.nextPage';

const TRANSLATIONS: Readonly<
  Record<SupportedLocale, Readonly<Record<ReviewsTranslationKey, string>>>
> = {
  en: {
    'reviews.title': 'Customer reviews',
    'reviews.summaryTitle': 'Rating summary',
    'reviews.totalReviews': 'reviews',
    'reviews.noReviews': 'No approved reviews yet.',
    'reviews.loading': 'Loading reviews...',
    'reviews.loadError': 'Could not load reviews.',
    'reviews.formTitle': 'Write a verified review',
    'reviews.orderLineId': 'Delivered order line ID',
    'reviews.rating': 'Star rating (1-5)',
    'reviews.titleField': 'Headline (optional)',
    'reviews.bodyField': 'Review text',
    'reviews.authorName': 'Display name (optional)',
    'reviews.submit': 'Submit review',
    'reviews.submitting': 'Submitting...',
    'reviews.submitSuccess': 'Review submitted and awaiting moderation.',
    'reviews.submitError': 'Could not submit review.',
    'reviews.validationOrderLine': 'Delivered order line ID is required.',
    'reviews.validationRating': 'Select a rating between 1 and 5 stars.',
    'reviews.validationBody': 'Review text is required.',
    'reviews.anonymous': 'Verified buyer',
    'reviews.prevPage': 'Previous',
    'reviews.nextPage': 'Next',
  },
  'ar-EG': {
    'reviews.title': 'تقييمات العملاء',
    'reviews.summaryTitle': 'ملخص التقييم',
    'reviews.totalReviews': 'تقييم',
    'reviews.noReviews': 'لا توجد تقييمات معتمدة بعد.',
    'reviews.loading': 'جارٍ تحميل التقييمات...',
    'reviews.loadError': 'تعذر تحميل التقييمات.',
    'reviews.formTitle': 'اكتب تقييماً موثقاً',
    'reviews.orderLineId': 'رقم عنصر الطلب المسلَّم',
    'reviews.rating': 'التقييم بالنجوم (1-5)',
    'reviews.titleField': 'عنوان التقييم (اختياري)',
    'reviews.bodyField': 'نص التقييم',
    'reviews.authorName': 'الاسم المعروض (اختياري)',
    'reviews.submit': 'إرسال التقييم',
    'reviews.submitting': 'جارٍ الإرسال...',
    'reviews.submitSuccess': 'تم إرسال التقييم وهو بانتظار المراجعة.',
    'reviews.submitError': 'تعذر إرسال التقييم.',
    'reviews.validationOrderLine': 'رقم عنصر الطلب المسلَّم مطلوب.',
    'reviews.validationRating': 'اختر تقييماً بين 1 و5 نجوم.',
    'reviews.validationBody': 'نص التقييم مطلوب.',
    'reviews.anonymous': 'مشترٍ موثق',
    'reviews.prevPage': 'السابق',
    'reviews.nextPage': 'التالي',
  },
};

export function translateReviews(
  locale: SupportedLocale,
  key: ReviewsTranslationKey,
): string {
  return TRANSLATIONS[locale][key];
}
