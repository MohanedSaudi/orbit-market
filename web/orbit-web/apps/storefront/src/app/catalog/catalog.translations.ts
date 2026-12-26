import { SupportedLocale } from '@orbit-web/shared/i18n';

export type CatalogTranslationKey =
  | 'home.title'
  | 'home.subtitle'
  | 'search.landmark'
  | 'search.queryLabel'
  | 'search.queryPlaceholder'
  | 'search.submitAction'
  | 'search.resetAction'
  | 'filters.landmark'
  | 'filters.categoryLabel'
  | 'filters.allCategories'
  | 'filters.brandLabel'
  | 'filters.brandPlaceholder'
  | 'filters.minPriceLabel'
  | 'filters.maxPriceLabel'
  | 'filters.minRatingLabel'
  | 'filters.anyRating'
  | 'filters.ratingOption'
  | 'filters.sortLabel'
  | 'sort.default'
  | 'sort.relevance'
  | 'sort.newest'
  | 'sort.priceAsc'
  | 'sort.priceDesc'
  | 'sort.ratingDesc'
  | 'results.landmark'
  | 'results.loading'
  | 'results.empty'
  | 'results.errorFallback'
  | 'results.invalidPriceRange'
  | 'results.retryAction'
  | 'results.countLabel'
  | 'results.priceUnavailable'
  | 'results.vatInclusive'
  | 'results.ratingLabel'
  | 'results.reviewsSuffix'
  | 'results.viewDetails'
  | 'pagination.landmark'
  | 'pagination.previous'
  | 'pagination.next'
  | 'pagination.pageLabel'
  | 'pdp.breadcrumbLandmark'
  | 'pdp.backToCatalog'
  | 'pdp.loading'
  | 'pdp.errorFallback'
  | 'pdp.retryAction'
  | 'pdp.storeLabel'
  | 'pdp.categoryLabel'
  | 'pdp.brandLabel'
  | 'pdp.skuLabel'
  | 'pdp.ratingLabel'
  | 'pdp.variantsHeading'
  | 'pdp.attributesHeading'
  | 'pdp.descriptionHeading'
  | 'pdp.stockInStock'
  | 'pdp.stockOutOfStock'
  | 'pdp.availableUnits'
  | 'pdp.traceIdLabel'
  | 'pdp.mediaAltFallback'
  | 'pdp.addToCart'
  | 'pdp.addingToCart'
  | 'pdp.addedToCart'
  | 'pdp.addToCartError'
  | 'pdp.viewCart';

export const CATALOG_TRANSLATIONS: Record<
  SupportedLocale,
  Record<CatalogTranslationKey, string>
> = {
  'ar-EG': {
    'home.title': 'تصفح سوق أوربت',
    'home.subtitle':
      'ابحث بالعربية أو الإنجليزية وصفِّ المنتجات حسب الفئة والسعر والعلامة التجارية والتقييم.',
    'search.landmark': 'البحث وتصفية المنتجات',
    'search.queryLabel': 'ابحث عن منتج',
    'search.queryPlaceholder': 'مثال: هاتف، سماعة، لابتوب...',
    'search.submitAction': 'بحث',
    'search.resetAction': 'إعادة ضبط الفلاتر',
    'filters.landmark': 'خيارات التصفية',
    'filters.categoryLabel': 'الفئة',
    'filters.allCategories': 'كل الفئات',
    'filters.brandLabel': 'العلامة التجارية',
    'filters.brandPlaceholder': 'مثال: أوربت',
    'filters.minPriceLabel': 'أقل سعر (ج.م)',
    'filters.maxPriceLabel': 'أعلى سعر (ج.م)',
    'filters.minRatingLabel': 'الحد الأدنى للتقييم',
    'filters.anyRating': 'أي تقييم',
    'filters.ratingOption': 'نجوم فأكثر',
    'filters.sortLabel': 'ترتيب حسب',
    'sort.default': 'الافتراضي',
    'sort.relevance': 'الأكثر صلة',
    'sort.newest': 'الأحدث',
    'sort.priceAsc': 'السعر: من الأقل للأعلى',
    'sort.priceDesc': 'السعر: من الأعلى للأقل',
    'sort.ratingDesc': 'الأعلى تقييماً',
    'results.landmark': 'نتائج المنتجات',
    'results.loading': 'جاري تحميل المنتجات...',
    'results.empty': 'لا توجد منتجات مطابقة لخيارات البحث الحالية.',
    'results.errorFallback':
      'تعذر تحميل المنتجات حالياً. يرجى المحاولة مرة أخرى.',
    'results.invalidPriceRange':
      'يرجى إدخال نطاق سعر صالح بحيث لا يتجاوز الحد الأدنى الحد الأقصى.',
    'results.retryAction': 'إعادة المحاولة',
    'results.countLabel': 'منتج معروض في هذه الصفحة',
    'results.priceUnavailable': 'السعر غير متاح حالياً',
    'results.vatInclusive': 'شامل ضريبة القيمة المضافة (14%)',
    'results.ratingLabel': 'التقييم',
    'results.reviewsSuffix': 'تقييم',
    'results.viewDetails': 'عرض التفاصيل',
    'pagination.landmark': 'التنقل بين صفحات النتائج',
    'pagination.previous': 'الصفحة السابقة',
    'pagination.next': 'الصفحة التالية',
    'pagination.pageLabel': 'الصفحة',
    'pdp.breadcrumbLandmark': 'مسار التنقل',
    'pdp.backToCatalog': 'العودة إلى تصفح المنتجات',
    'pdp.loading': 'جاري تحميل تفاصيل المنتج...',
    'pdp.errorFallback':
      'تعذر تحميل تفاصيل المنتج حالياً. يرجى المحاولة مرة أخرى.',
    'pdp.retryAction': 'إعادة المحاولة',
    'pdp.storeLabel': 'المتجر',
    'pdp.categoryLabel': 'الفئة',
    'pdp.brandLabel': 'العلامة التجارية',
    'pdp.skuLabel': 'رمز التخزين (SKU)',
    'pdp.ratingLabel': 'التقييم',
    'pdp.variantsHeading': 'اختر الخيار المناسب',
    'pdp.attributesHeading': 'المواصفات',
    'pdp.descriptionHeading': 'وصف المنتج',
    'pdp.stockInStock': 'متوفر في المخزون',
    'pdp.stockOutOfStock': 'غير متوفر حالياً',
    'pdp.availableUnits': 'قطعة متوفرة',
    'pdp.traceIdLabel': 'معرّف التتبع',
    'pdp.mediaAltFallback': 'صورة المنتج',
    'pdp.addToCart': 'أضف إلى السلة',
    'pdp.addingToCart': 'جاري الإضافة...',
    'pdp.addedToCart': 'تمت الإضافة إلى السلة بنجاح.',
    'pdp.addToCartError': 'تعذر إضافة المنتج إلى السلة حالياً.',
    'pdp.viewCart': 'عرض السلة',
  },
  en: {
    'home.title': 'Explore Orbit Market',
    'home.subtitle':
      'Search in Arabic or English and filter listings by category, price range, brand, and rating.',
    'search.landmark': 'Product search and filters',
    'search.queryLabel': 'Search products',
    'search.queryPlaceholder': 'e.g. phone, headphones, laptop...',
    'search.submitAction': 'Search',
    'search.resetAction': 'Reset filters',
    'filters.landmark': 'Filter options',
    'filters.categoryLabel': 'Category',
    'filters.allCategories': 'All categories',
    'filters.brandLabel': 'Brand',
    'filters.brandPlaceholder': 'e.g. Orbit',
    'filters.minPriceLabel': 'Min price (EGP)',
    'filters.maxPriceLabel': 'Max price (EGP)',
    'filters.minRatingLabel': 'Minimum rating',
    'filters.anyRating': 'Any rating',
    'filters.ratingOption': 'stars & up',
    'filters.sortLabel': 'Sort by',
    'sort.default': 'Default',
    'sort.relevance': 'Relevance',
    'sort.newest': 'Newest',
    'sort.priceAsc': 'Price: low to high',
    'sort.priceDesc': 'Price: high to low',
    'sort.ratingDesc': 'Highest rated',
    'results.landmark': 'Product listings',
    'results.loading': 'Loading listings...',
    'results.empty': 'No listings match your current search and filters.',
    'results.errorFallback':
      'Could not load listings right now. Please try again.',
    'results.invalidPriceRange':
      'Enter a valid non-negative price range where minimum does not exceed maximum.',
    'results.retryAction': 'Retry',
    'results.countLabel': 'listings shown on this page',
    'results.priceUnavailable': 'Price unavailable',
    'results.vatInclusive': 'VAT inclusive (14%)',
    'results.ratingLabel': 'Rating',
    'results.reviewsSuffix': 'reviews',
    'results.viewDetails': 'View details',
    'pagination.landmark': 'Search results pagination',
    'pagination.previous': 'Previous page',
    'pagination.next': 'Next page',
    'pagination.pageLabel': 'Page',
    'pdp.breadcrumbLandmark': 'Breadcrumb navigation',
    'pdp.backToCatalog': 'Back to catalog',
    'pdp.loading': 'Loading product details...',
    'pdp.errorFallback':
      'Could not load product details right now. Please try again.',
    'pdp.retryAction': 'Retry',
    'pdp.storeLabel': 'Store',
    'pdp.categoryLabel': 'Category',
    'pdp.brandLabel': 'Brand',
    'pdp.skuLabel': 'SKU',
    'pdp.ratingLabel': 'Rating',
    'pdp.variantsHeading': 'Select variant',
    'pdp.attributesHeading': 'Specifications',
    'pdp.descriptionHeading': 'Description',
    'pdp.stockInStock': 'In stock',
    'pdp.stockOutOfStock': 'Out of stock',
    'pdp.availableUnits': 'units available',
    'pdp.traceIdLabel': 'Trace ID',
    'pdp.mediaAltFallback': 'Product image',
    'pdp.addToCart': 'Add to Cart',
    'pdp.addingToCart': 'Adding...',
    'pdp.addedToCart': 'Added to cart.',
    'pdp.addToCartError': 'Could not add item to cart right now.',
    'pdp.viewCart': 'View Cart',
  },
};

export function translateCatalog(
  locale: SupportedLocale,
  key: CatalogTranslationKey,
): string {
  return CATALOG_TRANSLATIONS[locale][key];
}
