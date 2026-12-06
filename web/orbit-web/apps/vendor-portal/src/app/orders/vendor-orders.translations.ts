import { SupportedLocale } from '@orbit-web/shared/i18n';

export type VendorOrdersTranslationKey =
  | 'vendorOrders.title'
  | 'vendorOrders.subtitle'
  | 'vendorOrders.storeIdLabel'
  | 'vendorOrders.storeIdPlaceholder'
  | 'vendorOrders.storeIdInvalid'
  | 'vendorOrders.loadStoreAction'
  | 'vendorOrders.pickListHeading'
  | 'vendorOrders.pickListHint'
  | 'vendorOrders.loadingPickList'
  | 'vendorOrders.emptyPickList'
  | 'vendorOrders.confirmedAtLabel'
  | 'vendorOrders.skuLabel'
  | 'vendorOrders.qtyLabel'
  | 'vendorOrders.packAction'
  | 'vendorOrders.packingAction'
  | 'vendorOrders.packedReadyHeading'
  | 'vendorOrders.selectPackedLabel'
  | 'vendorOrders.carrierLabel'
  | 'vendorOrders.carrierPlaceholder'
  | 'vendorOrders.manualTrackingLabel'
  | 'vendorOrders.manualTrackingPlaceholder'
  | 'vendorOrders.createShipmentAction'
  | 'vendorOrders.creatingShipmentAction'
  | 'vendorOrders.shipmentCreatedTitle'
  | 'vendorOrders.manualFallbackBadge'
  | 'vendorOrders.labelLinkText'
  | 'vendorOrders.shipmentsHeading'
  | 'vendorOrders.emptyShipments'
  | 'vendorOrders.errorFallback';

export const VENDOR_ORDERS_TRANSLATIONS: Record<
  SupportedLocale,
  Record<VendorOrdersTranslationKey, string>
> = {
  'ar-EG': {
    'vendorOrders.title': 'قائمة التجهيز والشحنات',
    'vendorOrders.subtitle':
      'جهّز الطلبات المؤكدة بالترتيب الأقدم أولاً وأنشئ بوالص الشحن.',
    'vendorOrders.storeIdLabel': 'معرّف المتجر',
    'vendorOrders.storeIdPlaceholder': 'أدخل UUID الخاص بالمتجر...',
    'vendorOrders.storeIdInvalid': 'يرجى إدخال معرّف متجر UUID صحيح.',
    'vendorOrders.loadStoreAction': 'تحميل الطلبات',
    'vendorOrders.pickListHeading': 'قائمة التجهيز (الأقدم تأكيداً أولاً)',
    'vendorOrders.pickListHint':
      'تعرض الطلبات المؤكدة مرتبة حسب تاريخ التأكيد.',
    'vendorOrders.loadingPickList': 'جاري تحميل قائمة التجهيز...',
    'vendorOrders.emptyPickList': 'لا توجد طلبات مؤكدة بانتظار التجهيز.',
    'vendorOrders.confirmedAtLabel': 'تاريخ التأكيد',
    'vendorOrders.skuLabel': 'رمز المنتج',
    'vendorOrders.qtyLabel': 'الكمية',
    'vendorOrders.packAction': 'تحديد كمجهّز',
    'vendorOrders.packingAction': 'جاري التجهيز...',
    'vendorOrders.packedReadyHeading': 'جاهز لإنشاء الشحنة',
    'vendorOrders.selectPackedLabel': 'الطلب الفرعي المجهّز',
    'vendorOrders.carrierLabel': 'شركة الشحن (اختياري)',
    'vendorOrders.carrierPlaceholder': 'مثال: BOSTA أو ARAMEX',
    'vendorOrders.manualTrackingLabel': 'رقم تتبع يدوي (اختياري)',
    'vendorOrders.manualTrackingPlaceholder': 'يُستخدم عند الحاجة كبديل يدوي',
    'vendorOrders.createShipmentAction': 'إنشاء الشحنة',
    'vendorOrders.creatingShipmentAction': 'جاري إنشاء الشحنة...',
    'vendorOrders.shipmentCreatedTitle': 'تم إنشاء الشحنة بنجاح',
    'vendorOrders.manualFallbackBadge': 'تسجيل تتبع يدوي',
    'vendorOrders.labelLinkText': 'فتح بوليصة الشحن',
    'vendorOrders.shipmentsHeading': 'شحنات المتجر',
    'vendorOrders.emptyShipments': 'لا توجد شحنات مسجلة لهذا المتجر بعد.',
    'vendorOrders.errorFallback': 'تعذر تنفيذ الطلب حالياً.',
  },
  en: {
    'vendorOrders.title': 'Pick List & Shipments',
    'vendorOrders.subtitle':
      'Pack oldest confirmed orders first and book courier shipments.',
    'vendorOrders.storeIdLabel': 'Store ID',
    'vendorOrders.storeIdPlaceholder': 'Enter store UUID...',
    'vendorOrders.storeIdInvalid': 'Enter a valid store UUID.',
    'vendorOrders.loadStoreAction': 'Load Orders',
    'vendorOrders.pickListHeading': 'Pick List (Oldest Confirmed First)',
    'vendorOrders.pickListHint':
      'Confirmed lines are ordered oldest-first by confirmation timestamp.',
    'vendorOrders.loadingPickList': 'Loading pick list...',
    'vendorOrders.emptyPickList': 'No confirmed orders awaiting packing.',
    'vendorOrders.confirmedAtLabel': 'Confirmed',
    'vendorOrders.skuLabel': 'SKU',
    'vendorOrders.qtyLabel': 'Qty',
    'vendorOrders.packAction': 'Pack Order',
    'vendorOrders.packingAction': 'Packing...',
    'vendorOrders.packedReadyHeading': 'Ready to Create Shipment',
    'vendorOrders.selectPackedLabel': 'Packed Sub-order',
    'vendorOrders.carrierLabel': 'Carrier Code (Optional)',
    'vendorOrders.carrierPlaceholder': 'e.g. BOSTA or ARAMEX',
    'vendorOrders.manualTrackingLabel': 'Manual Tracking Number (Optional)',
    'vendorOrders.manualTrackingPlaceholder': 'Optional fallback tracking code',
    'vendorOrders.createShipmentAction': 'Create Shipment',
    'vendorOrders.creatingShipmentAction': 'Creating shipment...',
    'vendorOrders.shipmentCreatedTitle': 'Shipment Created',
    'vendorOrders.manualFallbackBadge': 'Manual fallback tracking',
    'vendorOrders.labelLinkText': 'Open Shipping Label',
    'vendorOrders.shipmentsHeading': 'Store Shipments',
    'vendorOrders.emptyShipments': 'No shipments booked for this store yet.',
    'vendorOrders.errorFallback': 'Could not complete the request right now.',
  },
};

export function translateVendorOrders(
  locale: SupportedLocale,
  key: VendorOrdersTranslationKey,
): string {
  return VENDOR_ORDERS_TRANSLATIONS[locale][key];
}
