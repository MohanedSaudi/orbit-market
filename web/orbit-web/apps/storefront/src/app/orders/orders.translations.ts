import { SupportedLocale } from '@orbit-web/shared/i18n';

export type OrdersTranslationKey =
  | 'orders.title'
  | 'orders.subtitle'
  | 'orders.filterLabel'
  | 'orders.filterAll'
  | 'orders.loading'
  | 'orders.empty'
  | 'orders.orderLabel'
  | 'orders.itemsLabel'
  | 'orders.totalLabel'
  | 'orders.placedAtLabel'
  | 'orders.timelineHeading'
  | 'orders.loadingTimeline'
  | 'orders.returnWindowLabel'
  | 'orders.cancelHeading'
  | 'orders.cancelReasonLabel'
  | 'orders.cancelReasonPlaceholder'
  | 'orders.cancelReasonRequired'
  | 'orders.cancelAction'
  | 'orders.cancellingAction'
  | 'orders.cancelSuccess'
  | 'orders.returnGuidanceTitle'
  | 'orders.returnGuidanceBody'
  | 'orders.shipmentHeading'
  | 'orders.carrierLabel'
  | 'orders.trackingNumberLabel'
  | 'orders.shipmentStatusLabel'
  | 'orders.noTrackingEvents'
  | 'orders.errorFallback'
  | 'orders.retryAction'
  | 'orders.status.PendingConfirmation'
  | 'orders.status.Confirmed'
  | 'orders.status.Packed'
  | 'orders.status.Shipped'
  | 'orders.status.Delivered'
  | 'orders.status.Completed'
  | 'orders.status.Cancelled';

export const ORDERS_TRANSLATIONS: Record<
  SupportedLocale,
  Record<OrdersTranslationKey, string>
> = {
  'ar-EG': {
    'orders.title': 'طلباتي وتتبع الشحن',
    'orders.subtitle':
      'تابع حالة طلباتك خطوة بخطوة أو قم بالإلغاء قبل تجهيز الشحنة.',
    'orders.filterLabel': 'تصفية حسب الحالة',
    'orders.filterAll': 'كل الطلبات',
    'orders.loading': 'جاري تحميل طلباتك...',
    'orders.empty': 'لا توجد طلبات مطابقة حالياً.',
    'orders.orderLabel': 'طلب فرعي',
    'orders.itemsLabel': 'المنتجات',
    'orders.totalLabel': 'الإجمالي',
    'orders.placedAtLabel': 'تاريخ الطلب',
    'orders.timelineHeading': 'سجل مراحل الطلب',
    'orders.loadingTimeline': 'جاري تحميل تفاصيل التتبع...',
    'orders.returnWindowLabel': 'تغلق نافذة الاسترجاع في',
    'orders.cancelHeading': 'إلغاء الطلب قبل التجهيز',
    'orders.cancelReasonLabel': 'سبب الإلغاء',
    'orders.cancelReasonPlaceholder': 'اكتب سبب إلغاء الطلب...',
    'orders.cancelReasonRequired': 'يرجى كتابة سبب الإلغاء (حتى 500 حرف).',
    'orders.cancelAction': 'إلغاء الطلب',
    'orders.cancellingAction': 'جاري الإلغاء...',
    'orders.cancelSuccess': 'تم إلغاء الطلب وإلغاء تفويض الدفع بنجاح.',
    'orders.returnGuidanceTitle': 'لا يمكن الإلغاء بعد الشحن — مسار الاسترجاع',
    'orders.returnGuidanceBody':
      'تم شحن هذا الطلب بالفعل ولا يمكن إلغاؤه. بعد الاستلام يمكنك تقديم طلب استرجاع خلال 14 يوماً.',
    'orders.shipmentHeading': 'تتبع شركة الشحن',
    'orders.carrierLabel': 'شركة الشحن',
    'orders.trackingNumberLabel': 'رقم التتبع',
    'orders.shipmentStatusLabel': 'حالة الشحنة',
    'orders.noTrackingEvents': 'لم يتم تسجيل تحديثات تتبع إضافية بعد.',
    'orders.errorFallback': 'تعذر تحميل بيانات الطلب حالياً.',
    'orders.retryAction': 'إعادة المحاولة',
    'orders.status.PendingConfirmation': 'في انتظار التأكيد',
    'orders.status.Confirmed': 'مؤكد',
    'orders.status.Packed': 'تم التجهيز',
    'orders.status.Shipped': 'تم الشحن',
    'orders.status.Delivered': 'تم التسليم',
    'orders.status.Completed': 'مكتمل',
    'orders.status.Cancelled': 'ملغى',
  },
  en: {
    'orders.title': 'My Orders & Tracking',
    'orders.subtitle':
      'Track sub-order milestones in real time or cancel before packing.',
    'orders.filterLabel': 'Filter by status',
    'orders.filterAll': 'All orders',
    'orders.loading': 'Loading your orders...',
    'orders.empty': 'No matching orders found.',
    'orders.orderLabel': 'Sub-order',
    'orders.itemsLabel': 'Items',
    'orders.totalLabel': 'Total',
    'orders.placedAtLabel': 'Placed',
    'orders.timelineHeading': 'Order Timeline',
    'orders.loadingTimeline': 'Loading timeline...',
    'orders.returnWindowLabel': 'Return window closes',
    'orders.cancelHeading': 'Cancel Order Before Packing',
    'orders.cancelReasonLabel': 'Cancellation reason',
    'orders.cancelReasonPlaceholder': 'Tell us why you want to cancel...',
    'orders.cancelReasonRequired':
      'Please enter a cancellation reason (max 500 characters).',
    'orders.cancelAction': 'Cancel Order',
    'orders.cancellingAction': 'Cancelling...',
    'orders.cancelSuccess': 'Order cancelled and payment authorization voided.',
    'orders.returnGuidanceTitle':
      'Cancellation Unavailable After Shipment — Return Flow',
    'orders.returnGuidanceBody':
      'This order has already shipped and can no longer be cancelled. Once delivered, you can start a return within the 14-day return window.',
    'orders.shipmentHeading': 'Courier Tracking',
    'orders.carrierLabel': 'Carrier',
    'orders.trackingNumberLabel': 'Tracking Number',
    'orders.shipmentStatusLabel': 'Shipment Status',
    'orders.noTrackingEvents': 'No courier scan events recorded yet.',
    'orders.errorFallback': 'Could not load order details right now.',
    'orders.retryAction': 'Retry',
    'orders.status.PendingConfirmation': 'Pending Confirmation',
    'orders.status.Confirmed': 'Confirmed',
    'orders.status.Packed': 'Packed',
    'orders.status.Shipped': 'Shipped',
    'orders.status.Delivered': 'Delivered',
    'orders.status.Completed': 'Completed',
    'orders.status.Cancelled': 'Cancelled',
  },
};

export function translateOrders(
  locale: SupportedLocale,
  key: OrdersTranslationKey,
): string {
  return ORDERS_TRANSLATIONS[locale][key];
}

export function translateOrderStatus(
  locale: SupportedLocale,
  status: string,
): string {
  const key = `orders.status.${status}` as OrdersTranslationKey;
  return ORDERS_TRANSLATIONS[locale][key] ?? status;
}
