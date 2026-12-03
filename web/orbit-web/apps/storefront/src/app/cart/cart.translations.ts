import { SupportedLocale } from '@orbit-web/shared/i18n';

export type CartTranslationKey =
  | 'cart.title'
  | 'cart.subtitle'
  | 'cart.loading'
  | 'cart.merging'
  | 'cart.mergedNotice'
  | 'cart.emptyTitle'
  | 'cart.emptyBody'
  | 'cart.continueShopping'
  | 'cart.vendorHeading'
  | 'cart.vendorSubtotal'
  | 'cart.skuLabel'
  | 'cart.unitPriceLabel'
  | 'cart.lineTotalLabel'
  | 'cart.quantityLabel'
  | 'cart.decreaseQuantity'
  | 'cart.increaseQuantity'
  | 'cart.removeItem'
  | 'cart.priceUnavailable'
  | 'cart.priceUnavailableNotice'
  | 'cart.vatInclusive'
  | 'cart.summaryHeading'
  | 'cart.vendorsCountLabel'
  | 'cart.itemsCountLabel'
  | 'cart.subtotalLabel'
  | 'cart.proceedCheckout'
  | 'cart.signInToCheckout'
  | 'cart.guestNotice'
  | 'cart.retryAction'
  | 'cart.errorFallback'
  | 'cart.traceIdLabel';

export const CART_TRANSLATIONS: Record<
  SupportedLocale,
  Record<CartTranslationKey, string>
> = {
  'ar-EG': {
    'cart.title': 'سلة التسوق',
    'cart.subtitle':
      'تُجمَّع منتجاتك حسب كل بائع مع تحديث الأسعار بالجنيه المصري شاملاً ضريبة القيمة المضافة.',
    'cart.loading': 'جاري تحميل سلة التسوق...',
    'cart.merging': 'جاري دمج سلة الزائر وتحديث الأسعار...',
    'cart.mergedNotice':
      'تم دمج عناصر سلة الزائر بنجاح في حسابك مع تحديث الأسعار.',
    'cart.emptyTitle': 'سلة التسوق فارغة حالياً',
    'cart.emptyBody': 'تصفح المنتجات وأضف ما تحتاجه من مختلف البائعين.',
    'cart.continueShopping': 'تصفح المنتجات',
    'cart.vendorHeading': 'بائع رقم',
    'cart.vendorSubtotal': 'إجمالي البائع',
    'cart.skuLabel': 'رمز المنتج',
    'cart.unitPriceLabel': 'سعر الوحدة',
    'cart.lineTotalLabel': 'الإجمالي',
    'cart.quantityLabel': 'الكمية',
    'cart.decreaseQuantity': 'تقليل الكمية',
    'cart.increaseQuantity': 'زيادة الكمية',
    'cart.removeItem': 'حذف',
    'cart.priceUnavailable': 'السعر غير متاح حالياً',
    'cart.priceUnavailableNotice':
      'يوجد منتج واحد أو أكثر بسعر غير متاح؛ يرجى حذفه قبل إتمام الشراء.',
    'cart.vatInclusive': 'شامل ضريبة القيمة المضافة 14%',
    'cart.summaryHeading': 'ملخص السلة',
    'cart.vendorsCountLabel': 'عدد البائعين',
    'cart.itemsCountLabel': 'إجمالي القطع',
    'cart.subtotalLabel': 'الإجمالي الفرعي',
    'cart.proceedCheckout': 'متابعة إتمام الطلب',
    'cart.signInToCheckout': 'تسجيل الدخول لإتمام الطلب',
    'cart.guestNotice':
      'أنت تتسوق كزائر. عند تسجيل الدخول سيتم دمج سلتك تلقائياً والانتقال لإتمام الطلب.',
    'cart.retryAction': 'إعادة المحاولة',
    'cart.errorFallback': 'تعذر تحديث سلة التسوق حالياً. يرجى المحاولة مجدداً.',
    'cart.traceIdLabel': 'معرّف التتبع',
  },
  en: {
    'cart.title': 'Shopping Cart',
    'cart.subtitle':
      'Items are grouped per vendor with refreshed VAT-inclusive EGP pricing.',
    'cart.loading': 'Loading your cart...',
    'cart.merging': 'Merging your guest cart and refreshing prices...',
    'cart.mergedNotice':
      'Your guest cart items were merged into your account with refreshed prices.',
    'cart.emptyTitle': 'Your cart is empty',
    'cart.emptyBody':
      'Browse the catalog to add products from one or more vendors.',
    'cart.continueShopping': 'Browse Catalog',
    'cart.vendorHeading': 'Vendor',
    'cart.vendorSubtotal': 'Vendor subtotal',
    'cart.skuLabel': 'SKU',
    'cart.unitPriceLabel': 'Unit price',
    'cart.lineTotalLabel': 'Line total',
    'cart.quantityLabel': 'Qty',
    'cart.decreaseQuantity': 'Decrease quantity',
    'cart.increaseQuantity': 'Increase quantity',
    'cart.removeItem': 'Remove',
    'cart.priceUnavailable': 'Price unavailable',
    'cart.priceUnavailableNotice':
      'One or more items have no active price. Remove them before checking out.',
    'cart.vatInclusive': 'VAT inclusive (14%)',
    'cart.summaryHeading': 'Cart Summary',
    'cart.vendorsCountLabel': 'Vendors',
    'cart.itemsCountLabel': 'Total items',
    'cart.subtotalLabel': 'Subtotal',
    'cart.proceedCheckout': 'Proceed to Checkout',
    'cart.signInToCheckout': 'Sign in to Checkout',
    'cart.guestNotice':
      'Shopping as a guest. Signing in automatically merges your cart and takes you to checkout.',
    'cart.retryAction': 'Retry',
    'cart.errorFallback': 'Could not update your cart right now. Please retry.',
    'cart.traceIdLabel': 'Trace ID',
  },
};

export function translateCart(
  locale: SupportedLocale,
  key: CartTranslationKey,
): string {
  return CART_TRANSLATIONS[locale][key];
}
