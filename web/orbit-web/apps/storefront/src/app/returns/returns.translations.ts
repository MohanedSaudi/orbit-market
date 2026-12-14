import { SupportedLocale } from '@orbit-web/shared/i18n';

export type ReturnsTranslationKey =
  | 'returns.title'
  | 'returns.subtitle'
  | 'returns.loadingOrders'
  | 'returns.emptyOrders'
  | 'returns.loadingTimeline'
  | 'returns.orderLabel'
  | 'returns.totalLabel'
  | 'returns.windowOpenPrefix'
  | 'returns.windowClosedTitle'
  | 'returns.windowClosedWithDate'
  | 'returns.windowClosedWithDays'
  | 'returns.windowClosedGeneric'
  | 'returns.notDeliveredNotice'
  | 'returns.reasonLabel'
  | 'returns.detailsLabel'
  | 'returns.detailsPlaceholder'
  | 'returns.photosLabel'
  | 'returns.photoPlaceholder'
  | 'returns.addPhotoAction'
  | 'returns.removePhotoAction'
  | 'returns.photoInvalid'
  | 'returns.photoLimitReached'
  | 'returns.photoDuplicate'
  | 'returns.submitAction'
  | 'returns.submittingAction'
  | 'returns.submittedTitle'
  | 'returns.returnIdLabel'
  | 'returns.maxRefundLabel'
  | 'returns.errorFallback'
  | 'returns.reason.Defective'
  | 'returns.reason.DamagedInTransit'
  | 'returns.reason.WrongItem'
  | 'returns.reason.NotAsDescribed'
  | 'returns.reason.ChangedMind'
  | 'returns.reason.Other';

export const RETURNS_TRANSLATIONS: Record<
  SupportedLocale,
  Record<ReturnsTranslationKey, string>
> = {
  'ar-EG': {
    'returns.title': 'طلب استرجاع',
    'returns.subtitle':
      'اختر طلباً تم تسليمه وأرفق سبب الاسترجاع وصوراً واضحة خلال نافذة الاسترجاع.',
    'returns.loadingOrders': 'جاري تحميل طلباتك...',
    'returns.emptyOrders': 'لا توجد طلبات متاحة للاسترجاع حالياً.',
    'returns.loadingTimeline': 'جاري التحقق من نافذة الاسترجاع...',
    'returns.orderLabel': 'طلب فرعي',
    'returns.totalLabel': 'الإجمالي',
    'returns.windowOpenPrefix': 'نافذة الاسترجاع مفتوحة حتى:',
    'returns.windowClosedTitle': 'أُغلقت نافذة الاسترجاع',
    'returns.windowClosedWithDate':
      'أُغلقت نافذة الاسترجاع لهذا الطلب في {deadline}. لم يعد بالإمكان تقديم طلب استرجاع.',
    'returns.windowClosedWithDays':
      'أُغلقت نافذة الاسترجاع ({days} يوماً) لهذا الطلب في {deadline}. لم يعد بالإمكان تقديم طلب استرجاع.',
    'returns.windowClosedGeneric':
      'أُغلقت نافذة الاسترجاع لهذا الطلب ولا يمكن تقديم طلب استرجاع جديد.',
    'returns.notDeliveredNotice':
      'يمكن تقديم طلب الاسترجاع فقط للطلبات التي تم تسليمها.',
    'returns.reasonLabel': 'سبب الاسترجاع',
    'returns.detailsLabel': 'تفاصيل إضافية (اختياري)',
    'returns.detailsPlaceholder': 'اشرح المشكلة أو حالة المنتج...',
    'returns.photosLabel': 'صور المنتج (حتى 5 روابط صور)',
    'returns.photoPlaceholder': 'https://cdn.orbit.eg/returns/photo.jpg',
    'returns.addPhotoAction': 'إضافة صورة',
    'returns.removePhotoAction': 'حذف',
    'returns.photoInvalid':
      'يرجى إدخال رابط صورة صالح يبدأ بـ https:// أو http:// أو /.',
    'returns.photoLimitReached': 'الحد الأقصى هو 5 صور لكل طلب استرجاع.',
    'returns.photoDuplicate': 'تمت إضافة رابط هذه الصورة بالفعل.',
    'returns.submitAction': 'إرسال طلب الاسترجاع',
    'returns.submittingAction': 'جاري الإرسال...',
    'returns.submittedTitle': 'تم إرسال طلب الاسترجاع بنجاح',
    'returns.returnIdLabel': 'رقم طلب الاسترجاع',
    'returns.maxRefundLabel': 'الحد الأقصى للاسترداد',
    'returns.errorFallback': 'تعذر تنفيذ طلب الاسترجاع حالياً.',
    'returns.reason.Defective': 'منتج معيب',
    'returns.reason.DamagedInTransit': 'تالف أثناء الشحن',
    'returns.reason.WrongItem': 'منتج خاطئ',
    'returns.reason.NotAsDescribed': 'مختلف عن الوصف',
    'returns.reason.ChangedMind': 'تغيير الرأي',
    'returns.reason.Other': 'سبب آخر',
  },
  en: {
    'returns.title': 'Request a Return',
    'returns.subtitle':
      'Select a delivered order, choose a reason, and attach photos within the return window.',
    'returns.loadingOrders': 'Loading your orders...',
    'returns.emptyOrders': 'No orders available for return right now.',
    'returns.loadingTimeline': 'Checking return window eligibility...',
    'returns.orderLabel': 'Sub-order',
    'returns.totalLabel': 'Total',
    'returns.windowOpenPrefix': 'Return window open until:',
    'returns.windowClosedTitle': 'Return Window Closed',
    'returns.windowClosedWithDate':
      'The return window for this order closed on {deadline}. New return requests are no longer accepted.',
    'returns.windowClosedWithDays':
      'The {days}-day return window for this order closed on {deadline}. New return requests are no longer accepted.',
    'returns.windowClosedGeneric':
      'The return window for this order has closed and returns can no longer be requested.',
    'returns.notDeliveredNotice':
      'Returns can only be requested once an order has been delivered.',
    'returns.reasonLabel': 'Return reason',
    'returns.detailsLabel': 'Additional details (optional)',
    'returns.detailsPlaceholder': 'Describe the issue or item condition...',
    'returns.photosLabel': 'Return photos (up to 5 photo URLs)',
    'returns.photoPlaceholder': 'https://cdn.orbit.eg/returns/photo.jpg',
    'returns.addPhotoAction': 'Add photo',
    'returns.removePhotoAction': 'Remove',
    'returns.photoInvalid':
      'Enter a valid photo URL starting with https://, http://, or /.',
    'returns.photoLimitReached':
      'You can attach at most 5 photos per return request.',
    'returns.photoDuplicate': 'This photo URL has already been added.',
    'returns.submitAction': 'Submit Return Request',
    'returns.submittingAction': 'Submitting...',
    'returns.submittedTitle': 'Return Request Submitted',
    'returns.returnIdLabel': 'Return Request ID',
    'returns.maxRefundLabel': 'Max refundable',
    'returns.errorFallback': 'Could not process the return request right now.',
    'returns.reason.Defective': 'Defective item',
    'returns.reason.DamagedInTransit': 'Damaged in transit',
    'returns.reason.WrongItem': 'Wrong item received',
    'returns.reason.NotAsDescribed': 'Not as described',
    'returns.reason.ChangedMind': 'Changed mind',
    'returns.reason.Other': 'Other',
  },
};

export function translateReturns(
  locale: SupportedLocale,
  key: ReturnsTranslationKey,
): string {
  return RETURNS_TRANSLATIONS[locale][key];
}

export function translateReturnReason(
  locale: SupportedLocale,
  reason: string,
): string {
  const key = `returns.reason.${reason}` as ReturnsTranslationKey;
  return RETURNS_TRANSLATIONS[locale][key] ?? reason;
}
