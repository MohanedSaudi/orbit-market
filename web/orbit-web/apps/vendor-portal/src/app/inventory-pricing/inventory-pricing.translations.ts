import { SupportedLocale } from '@orbit-web/shared/i18n';

export const INVENTORY_PRICING_TRANSLATIONS = {
  'ar-EG': {
    'inventoryPricing.title': 'إدارة المخزون وقوائم الأسعار',
    'inventoryPricing.subtitle':
      'تحديث كميات المخزون وتعديل أسعار وحدات SKU بالجنيه المصري عبر البوابة الآمنة.',
    'inventoryPricing.stockSectionTitle': 'تعديل المخزون',
    'inventoryPricing.stockItemId': 'معرّف عنصر المخزون (StockItemId)',
    'inventoryPricing.delta': 'التغيير في الكمية (Delta)',
    'inventoryPricing.reason': 'سبب التعديل',
    'inventoryPricing.reference': 'المرجع (اختياري)',
    'inventoryPricing.adjustStock': 'تطبيق تعديل المخزون',
    'inventoryPricing.adjusting': 'جارٍ التحديث...',
    'inventoryPricing.stockUpdated': 'تم تحديث المخزون بنجاح.',
    'inventoryPricing.stockInvalid':
      'أدخل معرّف عنصر مخزون صالحًا، وتغييرًا غير صفري، وسببًا واضحًا.',
    'inventoryPricing.skuCode': 'رمز SKU',
    'inventoryPricing.onHand': 'المخزون الفعلي',
    'inventoryPricing.reserved': 'المحجوز',
    'inventoryPricing.available': 'المتاح للبيع',
    'inventoryPricing.lowStockThreshold': 'حد التنبيه المنخفض',
    'inventoryPricing.updatedAt': 'آخر تحديث',
    'inventoryPricing.priceSectionTitle': 'إدارة أسعار وحدات SKU (EGP)',
    'inventoryPricing.skuId': 'معرّف وحدة SKU (SkuId)',
    'inventoryPricing.lookupPrice': 'جلب السعر الحالي',
    'inventoryPricing.loadingPrice': 'جارٍ الجلب...',
    'inventoryPricing.unitPriceEgp': 'سعر الوحدة (ج.م)',
    'inventoryPricing.effectiveFrom': 'ساري من (اختياري)',
    'inventoryPricing.effectiveTo': 'ساري حتى (اختياري)',
    'inventoryPricing.updatePrice': 'حفظ السعر بالجنيه المصري',
    'inventoryPricing.updatingPrice': 'جارٍ الحفظ...',
    'inventoryPricing.priceUpdated': 'تم تحديث سعر وحدة SKU بنجاح.',
    'inventoryPricing.priceInvalid':
      'أدخل معرّف SKU صالحًا وسعرًا صحيحًا بالجنيه المصري (أكبر من أو يساوي 0).',
    'inventoryPricing.skuIdRequired': 'أدخل معرّف SKU أولًا للبحث.',
    'inventoryPricing.taxRate': 'ضريبة القيمة المضافة',
    'inventoryPricing.pricedStatus': 'حالة التسعير',
    'inventoryPricing.priced': 'مسعّر',
    'inventoryPricing.unpriced': 'غير مسعّر',
  },
  en: {
    'inventoryPricing.title': 'Inventory & Price List Management',
    'inventoryPricing.subtitle':
      'Adjust SKU stock levels and manage EGP prices through the BFF.',
    'inventoryPricing.stockSectionTitle': 'Stock Adjustment',
    'inventoryPricing.stockItemId': 'Stock Item ID',
    'inventoryPricing.delta': 'Quantity Delta',
    'inventoryPricing.reason': 'Adjustment Reason',
    'inventoryPricing.reference': 'Reference (Optional)',
    'inventoryPricing.adjustStock': 'Apply Stock Adjustment',
    'inventoryPricing.adjusting': 'Adjusting...',
    'inventoryPricing.stockUpdated': 'Stock level updated.',
    'inventoryPricing.stockInvalid':
      'Enter a valid Stock Item ID, non-zero integer delta, and reason.',
    'inventoryPricing.skuCode': 'SKU Code',
    'inventoryPricing.onHand': 'On Hand',
    'inventoryPricing.reserved': 'Reserved',
    'inventoryPricing.available': 'Available',
    'inventoryPricing.lowStockThreshold': 'Low Stock Threshold',
    'inventoryPricing.updatedAt': 'Updated At',
    'inventoryPricing.priceSectionTitle': 'SKU Price Management (EGP)',
    'inventoryPricing.skuId': 'SKU ID',
    'inventoryPricing.lookupPrice': 'Lookup Current Price',
    'inventoryPricing.loadingPrice': 'Loading...',
    'inventoryPricing.unitPriceEgp': 'Unit Price (EGP)',
    'inventoryPricing.effectiveFrom': 'Effective From (Optional)',
    'inventoryPricing.effectiveTo': 'Effective To (Optional)',
    'inventoryPricing.updatePrice': 'Save EGP Price',
    'inventoryPricing.updatingPrice': 'Saving...',
    'inventoryPricing.priceUpdated': 'SKU price updated.',
    'inventoryPricing.priceInvalid':
      'Enter a valid SKU ID and non-negative EGP price (up to 2 decimal places).',
    'inventoryPricing.skuIdRequired': 'Enter a SKU ID before looking up.',
    'inventoryPricing.taxRate': 'VAT Rate',
    'inventoryPricing.pricedStatus': 'Status',
    'inventoryPricing.priced': 'Priced',
    'inventoryPricing.unpriced': 'Unpriced',
  },
} as const;

export type InventoryPricingTranslationKey =
  keyof (typeof INVENTORY_PRICING_TRANSLATIONS)['en'];

export function translateInventoryPricing(
  locale: SupportedLocale,
  key: InventoryPricingTranslationKey,
): string {
  return INVENTORY_PRICING_TRANSLATIONS[locale][key];
}
