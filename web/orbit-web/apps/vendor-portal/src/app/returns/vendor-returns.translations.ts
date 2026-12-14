import { SupportedLocale } from '@orbit-web/shared/i18n';

export type VendorReturnsTranslationKey =
  | 'vendorReturns.title'
  | 'vendorReturns.subtitle'
  | 'vendorReturns.storeIdLabel'
  | 'vendorReturns.storeIdPlaceholder'
  | 'vendorReturns.storeIdInvalid'
  | 'vendorReturns.loadStoreAction'
  | 'vendorReturns.returnsHeading'
  | 'vendorReturns.statusFilterLabel'
  | 'vendorReturns.statusAll'
  | 'vendorReturns.loading'
  | 'vendorReturns.emptyReturns'
  | 'vendorReturns.reasonLabel'
  | 'vendorReturns.maxRefundLabel'
  | 'vendorReturns.photosLabel'
  | 'vendorReturns.approveAction'
  | 'vendorReturns.rejectReasonLabel'
  | 'vendorReturns.rejectReasonPlaceholder'
  | 'vendorReturns.rejectReasonRequired'
  | 'vendorReturns.rejectAction'
  | 'vendorReturns.receiveShipmentAction'
  | 'vendorReturns.receiveRecorded'
  | 'vendorReturns.inspectHeading'
  | 'vendorReturns.stockItemIdLabel'
  | 'vendorReturns.stockItemIdInvalid'
  | 'vendorReturns.quantityLabel'
  | 'vendorReturns.conditionLabel'
  | 'vendorReturns.conditionGood'
  | 'vendorReturns.conditionDamaged'
  | 'vendorReturns.notesLabel'
  | 'vendorReturns.recordInspectionAction'
  | 'vendorReturns.inspectionRecordedPrefix'
  | 'vendorReturns.completeReturnAction'
  | 'vendorReturns.damagedHeading'
  | 'vendorReturns.emptyDamaged'
  | 'vendorReturns.partialCancelHeading'
  | 'vendorReturns.emptyPickList'
  | 'vendorReturns.cancelLineReasonPlaceholder'
  | 'vendorReturns.cancelLineReasonRequired'
  | 'vendorReturns.cancelLineAction'
  | 'vendorReturns.cancelLineSuccess'
  | 'vendorReturns.errorFallback';

export const VENDOR_RETURNS_TRANSLATIONS: Record<
  SupportedLocale,
  Record<VendorReturnsTranslationKey, string>
> = {
  'ar-EG': {
    'vendorReturns.title': 'المرتجعات وإلغاء البنود',
    'vendorReturns.subtitle':
      'راجع طلبات الاسترجاع وسجّل فحص الحالة (سليم/تالف) أو ألغِ البنود غير المتوفرة قبل التجهيز.',
    'vendorReturns.storeIdLabel': 'معرّف المتجر',
    'vendorReturns.storeIdPlaceholder': 'أدخل UUID المتجر...',
    'vendorReturns.storeIdInvalid': 'يرجى إدخال معرّف متجر UUID صحيح.',
    'vendorReturns.loadStoreAction': 'تحميل البيانات',
    'vendorReturns.returnsHeading': 'طلبات الاسترجاع',
    'vendorReturns.statusFilterLabel': 'تصفية حسب الحالة',
    'vendorReturns.statusAll': 'الكل',
    'vendorReturns.loading': 'جاري التحميل...',
    'vendorReturns.emptyReturns': 'لا توجد طلبات استرجاع حالياً.',
    'vendorReturns.reasonLabel': 'السبب',
    'vendorReturns.maxRefundLabel': 'الحد الأقصى للاسترداد',
    'vendorReturns.photosLabel': 'الصور المرفقة',
    'vendorReturns.approveAction': 'موافقة على الاسترجاع',
    'vendorReturns.rejectReasonLabel': 'سبب الرفض',
    'vendorReturns.rejectReasonPlaceholder': 'اكتب سبب رفض الاسترجاع...',
    'vendorReturns.rejectReasonRequired': 'سبب الرفض مطلوب (حتى 500 حرف).',
    'vendorReturns.rejectAction': 'رفض الاسترجاع',
    'vendorReturns.receiveShipmentAction': 'تسجيل استلام المرتجع بالمخزن',
    'vendorReturns.receiveRecorded': 'تم تسجيل استلام شحنة المرتجع.',
    'vendorReturns.inspectHeading': 'فحص المنتج المرتجع',
    'vendorReturns.stockItemIdLabel': 'معرّف بند المخزون (UUID)',
    'vendorReturns.stockItemIdInvalid':
      'يرجى إدخال معرّف بند مخزون UUID صحيح وكمية موجبة.',
    'vendorReturns.quantityLabel': 'الكمية',
    'vendorReturns.conditionLabel': 'نتيجة الفحص',
    'vendorReturns.conditionGood': 'سليم (إعادة للمخزون)',
    'vendorReturns.conditionDamaged': 'تالف (مخزون تالف)',
    'vendorReturns.notesLabel': 'ملاحظات الفحص',
    'vendorReturns.recordInspectionAction': 'تسجيل الفحص',
    'vendorReturns.inspectionRecordedPrefix': 'نتيجة الفحص المسجلة:',
    'vendorReturns.completeReturnAction': 'إكمال الاسترجاع والاسترداد',
    'vendorReturns.damagedHeading': 'سجل المخزون التالف',
    'vendorReturns.emptyDamaged': 'لا توجد وحدات تالفة مسجلة.',
    'vendorReturns.partialCancelHeading': 'إلغاء بند غير متوفر بالمخزون',
    'vendorReturns.emptyPickList': 'لا توجد بنود مؤكدة متاحة للإلغاء الجزئي.',
    'vendorReturns.cancelLineReasonPlaceholder': 'مثال: نفاد الكمية من المخزن',
    'vendorReturns.cancelLineReasonRequired': 'يرجى إدخال سبب إلغاء البند.',
    'vendorReturns.cancelLineAction': 'إلغاء البند',
    'vendorReturns.cancelLineSuccess':
      'تم إلغاء البند وتحديث إجمالي الطلب المتبقي:',
    'vendorReturns.errorFallback': 'تعذر تنفيذ العملية حالياً.',
  },
  en: {
    'vendorReturns.title': 'Returns & Partial Line Cancellation',
    'vendorReturns.subtitle':
      'Approve or reject buyer returns, record Good/Damaged inspections, or cancel out-of-stock order lines.',
    'vendorReturns.storeIdLabel': 'Store ID',
    'vendorReturns.storeIdPlaceholder': 'Enter store UUID...',
    'vendorReturns.storeIdInvalid': 'Enter a valid store UUID.',
    'vendorReturns.loadStoreAction': 'Load Store Data',
    'vendorReturns.returnsHeading': 'Return Requests',
    'vendorReturns.statusFilterLabel': 'Filter by status',
    'vendorReturns.statusAll': 'All',
    'vendorReturns.loading': 'Loading...',
    'vendorReturns.emptyReturns': 'No return requests found.',
    'vendorReturns.reasonLabel': 'Reason',
    'vendorReturns.maxRefundLabel': 'Max refundable',
    'vendorReturns.photosLabel': 'Buyer photos',
    'vendorReturns.approveAction': 'Approve Return',
    'vendorReturns.rejectReasonLabel': 'Rejection reason',
    'vendorReturns.rejectReasonPlaceholder':
      'Explain why this return is rejected...',
    'vendorReturns.rejectReasonRequired':
      'Rejection reason is required (max 500 chars).',
    'vendorReturns.rejectAction': 'Reject Return',
    'vendorReturns.receiveShipmentAction': 'Mark Return Received',
    'vendorReturns.receiveRecorded': 'Return shipment receipt recorded.',
    'vendorReturns.inspectHeading': 'Warehouse Inspection',
    'vendorReturns.stockItemIdLabel': 'Stock Item ID (UUID)',
    'vendorReturns.stockItemIdInvalid':
      'Enter a valid stock item UUID and quantity > 0.',
    'vendorReturns.quantityLabel': 'Quantity',
    'vendorReturns.conditionLabel': 'Condition',
    'vendorReturns.conditionGood': 'Good (Restock)',
    'vendorReturns.conditionDamaged': 'Damaged (Quarantine)',
    'vendorReturns.notesLabel': 'Inspection notes',
    'vendorReturns.recordInspectionAction': 'Record Inspection',
    'vendorReturns.inspectionRecordedPrefix': 'Inspection recorded:',
    'vendorReturns.completeReturnAction': 'Complete Return & Refund',
    'vendorReturns.damagedHeading': 'Damaged Stock Log',
    'vendorReturns.emptyDamaged': 'No damaged stock entries recorded.',
    'vendorReturns.partialCancelHeading': 'Cancel Out-of-Stock Order Line',
    'vendorReturns.emptyPickList':
      'No confirmed pick-list lines available for partial cancel.',
    'vendorReturns.cancelLineReasonPlaceholder': 'e.g. SKU out of stock',
    'vendorReturns.cancelLineReasonRequired':
      'Enter a cancellation reason for this line.',
    'vendorReturns.cancelLineAction': 'Cancel Line',
    'vendorReturns.cancelLineSuccess':
      'Order line cancelled. Remaining sub-order total:',
    'vendorReturns.errorFallback':
      'Could not complete the operation right now.',
  },
};

export function translateVendorReturns(
  locale: SupportedLocale,
  key: VendorReturnsTranslationKey,
): string {
  return VENDOR_RETURNS_TRANSLATIONS[locale][key];
}
