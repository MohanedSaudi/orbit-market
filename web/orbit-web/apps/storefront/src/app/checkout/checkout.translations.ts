import { SupportedLocale } from '@orbit-web/shared/i18n';

export type CheckoutTranslationKey =
  | 'checkout.title'
  | 'checkout.subtitle'
  | 'checkout.loadingCart'
  | 'checkout.emptyCart'
  | 'checkout.backToCart'
  | 'checkout.mergedNotice'
  | 'checkout.shippingHeading'
  | 'checkout.recipientLabel'
  | 'checkout.phoneLabel'
  | 'checkout.phoneHint'
  | 'checkout.phoneError'
  | 'checkout.line1Label'
  | 'checkout.line2Label'
  | 'checkout.cityLabel'
  | 'checkout.governorateLabel'
  | 'checkout.postalCodeLabel'
  | 'checkout.couponLabel'
  | 'checkout.promoApply'
  | 'checkout.promoClear'
  | 'checkout.promoRefusedFallback'
  | 'checkout.discountLabel'
  | 'checkout.netTotalLabel'
  | 'checkout.paymentHeading'
  | 'checkout.methodCard'
  | 'checkout.methodMeeza'
  | 'checkout.methodMobileWallet'
  | 'checkout.summaryHeading'
  | 'checkout.vendorRow'
  | 'checkout.subtotalLabel'
  | 'checkout.vatInclusive'
  | 'checkout.submitAction'
  | 'checkout.submittingAction'
  | 'checkout.redirectingNotice'
  | 'checkout.inProgressConflict'
  | 'checkout.requiredFieldError'
  | 'checkout.errorFallback'
  | 'checkout.traceIdLabel'
  | 'return.title'
  | 'return.missingOrderGroup'
  | 'return.pollingNotice'
  | 'return.stepStarted'
  | 'return.stepPriced'
  | 'return.stepStockReserved'
  | 'return.stepPaymentInitiated'
  | 'return.stepCompensating'
  | 'return.stepCompleted'
  | 'return.stepRejected'
  | 'return.stepExpired'
  | 'return.orderGroupLabel'
  | 'return.totalLabel'
  | 'return.subOrdersHeading'
  | 'return.failureReasonLabel'
  | 'return.timeoutNotice'
  | 'return.refreshStatus'
  | 'return.retryCheckout'
  | 'return.continueShopping';

export const CHECKOUT_TRANSLATIONS: Record<
  SupportedLocale,
  Record<CheckoutTranslationKey, string>
> = {
  'ar-EG': {
    'checkout.title': 'إتمام الطلب',
    'checkout.subtitle':
      'أدخل عنوان الشحن داخل مصر واختر وسيلة الدفع لإتمام طلبك من جميع البائعين دفعة واحدة.',
    'checkout.loadingCart': 'جاري تجهيز ملخص سلتك...',
    'checkout.emptyCart': 'لا توجد منتجات في السلة لإتمام الطلب.',
    'checkout.backToCart': 'العودة إلى سلة التسوق',
    'checkout.mergedNotice':
      'تم دمج عناصر سلة الزائر في حسابك بنجاح مع تحديث الأسعار.',
    'checkout.shippingHeading': 'عنوان الشحن (مصر)',
    'checkout.recipientLabel': 'اسم المستلم',
    'checkout.phoneLabel': 'رقم الهاتف المحمول (مصر)',
    'checkout.phoneHint': 'مثال: 01012345678 أو +201012345678',
    'checkout.phoneError':
      'يرجى إدخال رقم هاتف محمول مصري صحيح يبدأ بـ 010 أو 011 أو 012 أو 015.',
    'checkout.line1Label': 'العنوان التفصيلي (الشارع والمبنى)',
    'checkout.line2Label': 'تفاصيل إضافية (اختياري)',
    'checkout.cityLabel': 'المدينة / الحي',
    'checkout.governorateLabel': 'المحافظة',
    'checkout.postalCodeLabel': 'الرمز البريدي (اختياري)',
    'checkout.couponLabel': 'كود الخصم (اختياري)',
    'checkout.promoApply': 'تطبيق',
    'checkout.promoClear': 'إزالة',
    'checkout.promoRefusedFallback': 'تعذر تطبيق كود الخصم.',
    'checkout.discountLabel': 'الخصم',
    'checkout.netTotalLabel': 'الإجمالي الصافي',
    'checkout.paymentHeading': 'طريقة الدفع',
    'checkout.methodCard': 'بطاقة بنكية (فيزا / ماستركارد)',
    'checkout.methodMeeza': 'بطاقة ميزة',
    'checkout.methodMobileWallet': 'محفظة إلكترونية',
    'checkout.summaryHeading': 'ملخص الطلب متعدد البائعين',
    'checkout.vendorRow': 'بائع رقم',
    'checkout.subtotalLabel': 'الإجمالي التقديري',
    'checkout.vatInclusive': 'شامل ضريبة القيمة المضافة 14%',
    'checkout.submitAction': 'تأكيد والدفع بأمان',
    'checkout.submittingAction': 'جاري تجهيز الدفع...',
    'checkout.redirectingNotice': 'جاري التحويل إلى صفحة التحقق الآمن 3DS...',
    'checkout.inProgressConflict':
      'طلبك قيد التنفيذ بالفعل. يرجى الانتظار قليلاً قبل إعادة المحاولة.',
    'checkout.requiredFieldError': 'هذا الحقل مطلوب.',
    'checkout.errorFallback':
      'تعذر بدء إتمام الطلب حالياً. يرجى مراجعة البيانات والمحاولة مجدداً.',
    'checkout.traceIdLabel': 'معرّف التتبع',
    'return.title': 'حالة الطلب بعد الدفع',
    'return.missingOrderGroup': 'تعذر العثور على رقم مجموعة الطلب.',
    'return.pollingNotice':
      'جاري التحقق من تأكيد الدفع وإنشاء طلبات البائعين...',
    'return.stepStarted': 'تم بدء إتمام الطلب',
    'return.stepPriced': 'تم تسعير السلة',
    'return.stepStockReserved': 'تم حجز المخزون',
    'return.stepPaymentInitiated': 'في انتظار تأكيد الدفع (3DS)',
    'return.stepCompensating': 'جاري معالجة إلغاء الحجز',
    'return.stepCompleted': 'تم تأكيد طلبك بنجاح',
    'return.stepRejected': 'تعذر إتمام الدفع وتم رفض الطلب',
    'return.stepExpired': 'انتهت مهلة إتمام الطلب',
    'return.orderGroupLabel': 'رقم مجموعة الطلب',
    'return.totalLabel': 'الإجمالي النهائي',
    'return.subOrdersHeading': 'الطلبات الفرعية حسب البائع',
    'return.failureReasonLabel': 'سبب التعذر',
    'return.timeoutNotice':
      'ما زالت عملية التحقق من الدفع قيد المعالجة. يمكنك تحديث الحالة الآن.',
    'return.refreshStatus': 'تحديث الحالة',
    'return.retryCheckout': 'المحاولة مرة أخرى',
    'return.continueShopping': 'متابعة التسوق',
  },
  en: {
    'checkout.title': 'Checkout',
    'checkout.subtitle':
      'Enter your Egyptian shipping address and choose a payment method for your multi-vendor order.',
    'checkout.loadingCart': 'Preparing your cart summary...',
    'checkout.emptyCart': 'Your cart is empty. Add items before checking out.',
    'checkout.backToCart': 'Back to Cart',
    'checkout.mergedNotice':
      'Your guest cart was merged into your account with refreshed EGP prices.',
    'checkout.shippingHeading': 'Shipping Address (Egypt)',
    'checkout.recipientLabel': 'Recipient Name',
    'checkout.phoneLabel': 'Egyptian Mobile Phone',
    'checkout.phoneHint': 'Example: 01012345678 or +201012345678',
    'checkout.phoneError':
      'Enter a valid Egyptian mobile number starting with 010, 011, 012, or 015.',
    'checkout.line1Label': 'Street Address (Line 1)',
    'checkout.line2Label': 'Apartment / Landmark (Optional)',
    'checkout.cityLabel': 'City / District',
    'checkout.governorateLabel': 'Governorate',
    'checkout.postalCodeLabel': 'Postal Code (Optional)',
    'checkout.couponLabel': 'Coupon Code (Optional)',
    'checkout.promoApply': 'Apply',
    'checkout.promoClear': 'Clear',
    'checkout.promoRefusedFallback': 'Could not apply promo code.',
    'checkout.discountLabel': 'Discount',
    'checkout.netTotalLabel': 'Net Total',
    'checkout.paymentHeading': 'Payment Method',
    'checkout.methodCard': 'Credit / Debit Card (Visa / Mastercard)',
    'checkout.methodMeeza': 'Meeza Card',
    'checkout.methodMobileWallet': 'Mobile Wallet',
    'checkout.summaryHeading': 'Multi-Vendor Order Summary',
    'checkout.vendorRow': 'Vendor',
    'checkout.subtotalLabel': 'Estimated Subtotal',
    'checkout.vatInclusive': 'VAT inclusive (14%)',
    'checkout.submitAction': 'Place Order & Pay Securely',
    'checkout.submittingAction': 'Starting checkout...',
    'checkout.redirectingNotice': 'Redirecting to 3DS payment verification...',
    'checkout.inProgressConflict':
      'Your checkout request is already in progress. Wait a moment before retrying.',
    'checkout.requiredFieldError': 'This field is required.',
    'checkout.errorFallback':
      'Could not start checkout right now. Please review your details and retry.',
    'checkout.traceIdLabel': 'Trace ID',
    'return.title': 'Order Status',
    'return.missingOrderGroup': 'Could not find an OrderGroup ID to track.',
    'return.pollingNotice':
      'Confirming payment authorization and creating vendor sub-orders...',
    'return.stepStarted': 'Checkout Started',
    'return.stepPriced': 'Cart Priced',
    'return.stepStockReserved': 'Stock Reserved',
    'return.stepPaymentInitiated': 'Awaiting 3DS Payment Confirmation',
    'return.stepCompensating': 'Releasing Reservation',
    'return.stepCompleted': 'Order Confirmed',
    'return.stepRejected': 'Payment Declined / Order Rejected',
    'return.stepExpired': 'Checkout Session Expired',
    'return.orderGroupLabel': 'Order Group ID',
    'return.totalLabel': 'Grand Total',
    'return.subOrdersHeading': 'Vendor Sub-Orders Created',
    'return.failureReasonLabel': 'Failure Reason',
    'return.timeoutNotice':
      'Payment confirmation is taking longer than expected. Refresh to check again.',
    'return.refreshStatus': 'Refresh Status',
    'return.retryCheckout': 'Try Checkout Again',
    'return.continueShopping': 'Continue Shopping',
  },
};

export function translateCheckout(
  locale: SupportedLocale,
  key: CheckoutTranslationKey,
): string {
  return CHECKOUT_TRANSLATIONS[locale][key];
}
