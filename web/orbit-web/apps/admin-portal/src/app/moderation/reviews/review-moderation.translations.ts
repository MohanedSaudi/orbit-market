import { SupportedLocale } from '@orbit-web/shared/i18n';

export type ReviewModerationTranslationKey =
  | 'revMod.title'
  | 'revMod.manualTitle'
  | 'revMod.reviewId'
  | 'revMod.reason'
  | 'revMod.approve'
  | 'revMod.reject'
  | 'revMod.empty'
  | 'revMod.approvedOk'
  | 'revMod.rejectedOk'
  | 'revMod.actionError'
  | 'revMod.reviewIdRequired'
  | 'revMod.reasonRequired';

const TRANSLATIONS: Readonly<
  Record<
    SupportedLocale,
    Readonly<Record<ReviewModerationTranslationKey, string>>
  >
> = {
  en: {
    'revMod.title': 'Review moderation queue',
    'revMod.manualTitle': 'Moderate review by ID',
    'revMod.reviewId': 'Review ID',
    'revMod.reason': 'Rejection reason',
    'revMod.approve': 'Approve',
    'revMod.reject': 'Reject',
    'revMod.empty': 'No pending reviews loaded.',
    'revMod.approvedOk': 'Review approved.',
    'revMod.rejectedOk': 'Review rejected.',
    'revMod.actionError': 'Could not moderate review.',
    'revMod.reviewIdRequired': 'Review ID is required.',
    'revMod.reasonRequired': 'Rejection reason is required.',
  },
  'ar-EG': {
    'revMod.title': 'قائمة مراجعة التقييمات',
    'revMod.manualTitle': 'مراجعة تقييم برقم المعرّف',
    'revMod.reviewId': 'معرّف التقييم',
    'revMod.reason': 'سبب الرفض',
    'revMod.approve': 'اعتماد',
    'revMod.reject': 'رفض',
    'revMod.empty': 'لا توجد تقييمات معلقة محملة.',
    'revMod.approvedOk': 'تم اعتماد التقييم.',
    'revMod.rejectedOk': 'تم رفض التقييم.',
    'revMod.actionError': 'تعذر تنفيذ المراجعة.',
    'revMod.reviewIdRequired': 'معرّف التقييم مطلوب.',
    'revMod.reasonRequired': 'سبب الرفض مطلوب.',
  },
};

export function translateReviewModeration(
  locale: SupportedLocale,
  key: ReviewModerationTranslationKey,
): string {
  return TRANSLATIONS[locale][key];
}
