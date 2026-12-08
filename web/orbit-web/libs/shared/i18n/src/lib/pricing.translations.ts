import { SupportedLocale } from './locale.types';

export type PricingTranslationKey =
  | 'promotions.pageTitle'
  | 'promotions.pageSubtitle'
  | 'promotions.storeIdLabel'
  | 'promotions.storeIdPlaceholder'
  | 'promotions.loadStoreData'
  | 'promotions.tabList'
  | 'promotions.tabCreatePromotion'
  | 'promotions.tabCreateCoupon'
  | 'promotions.tabCampaigns'
  | 'promotions.activePromotionsTitle'
  | 'promotions.activeCouponsTitle'
  | 'promotions.emptyPromotions'
  | 'promotions.emptyCoupons'
  | 'promotions.emptyCampaigns'
  | 'promotions.statusActive'
  | 'promotions.statusInactive'
  | 'promotions.activate'
  | 'promotions.deactivate'
  | 'promotions.loading'
  | 'promotions.builderTitle'
  | 'promotions.nameLabel'
  | 'promotions.discountKindLabel'
  | 'promotions.kindPercentage'
  | 'promotions.kindFixedAmount'
  | 'promotions.kindBuyXGetY'
  | 'promotions.kindMultiBuy'
  | 'promotions.stageLabel'
  | 'promotions.stageItem'
  | 'promotions.stageBasket'
  | 'promotions.stageShipping'
  | 'promotions.stackingGroupLabel'
  | 'promotions.stackingExclusive'
  | 'promotions.stackingStackable'
  | 'promotions.priorityLabel'
  | 'promotions.percentageLabel'
  | 'promotions.amountEgpLabel'
  | 'promotions.maxDiscountEgpLabel'
  | 'promotions.minBasketEgpLabel'
  | 'promotions.buyQuantityLabel'
  | 'promotions.getQuantityLabel'
  | 'promotions.budgetCapEgpLabel'
  | 'promotions.startsAtLabel'
  | 'promotions.endsAtLabel'
  | 'promotions.targetSkusLabel'
  | 'promotions.targetSkusHint'
  | 'promotions.allowsCouponStackingLabel'
  | 'promotions.submitPromotion'
  | 'promotions.promotionCreated'
  | 'promotions.previewTitle'
  | 'promotions.previewUnitPriceLabel'
  | 'promotions.previewQuantityLabel'
  | 'promotions.previewOriginalTotal'
  | 'promotions.previewDiscountAmount'
  | 'promotions.previewFinalTotal'
  | 'promotions.previewMinBasketNotMet'
  | 'promotions.couponBuilderTitle'
  | 'promotions.couponCodeLabel'
  | 'promotions.globalCapLabel'
  | 'promotions.perUserLimitLabel'
  | 'promotions.isStackableLabel'
  | 'promotions.allowFlashSaleLabel'
  | 'promotions.submitCoupon'
  | 'promotions.couponCreated'
  | 'promotions.campaignsTitle'
  | 'promotions.campaignsSubtitle'
  | 'promotions.campaignWindow'
  | 'promotions.campaignFunding'
  | 'promotions.joinCampaign'
  | 'promotions.optInTitle'
  | 'promotions.optInSubmit'
  | 'promotions.optInCancel'
  | 'promotions.optInSuccess'
  | 'promotions.validationStoreIdRequired'
  | 'promotions.validationNameRequired'
  | 'promotions.validationCodeRequired'
  | 'promotions.validationDateWindowInvalid'
  | 'promotions.validationPercentageInvalid'
  | 'promotions.validationAmountInvalid'
  | 'promotions.validationBuyGetInvalid'
  | 'promotions.validationSkusRequired'
  | 'promotions.errorPlatformSubsidyNotPermitted'
  | 'promotions.errorUnauthorizedSkuScope'
  | 'promotions.errorCampaignWindowExceeded'
  | 'promotions.errorGeneric';

export const PRICING_TRANSLATIONS: Record<
  SupportedLocale,
  Record<PricingTranslationKey, string>
> = {
  'ar-EG': {
    'promotions.pageTitle': 'العروض الترويجية والكوبونات والحملات',
    'promotions.pageSubtitle':
      'أنشئ عروض متجرك وأكواد الخصم وانضم إلى حملات المنصة الموسمية.',
    'promotions.storeIdLabel': 'معرّف المتجر (Store ID)',
    'promotions.storeIdPlaceholder': 'أدخل UUID الخاص بالمتجر',
    'promotions.loadStoreData': 'تحديث القائمة',
    'promotions.tabList': 'العروض والكوبونات',
    'promotions.tabCreatePromotion': 'إنشاء عرض ترويجي',
    'promotions.tabCreateCoupon': 'إنشاء كوبون خصم',
    'promotions.tabCampaigns': 'حملات المنصة',
    'promotions.activePromotionsTitle': 'العروض الترويجية الحالية',
    'promotions.activeCouponsTitle': 'كوبونات الخصم الحالية',
    'promotions.emptyPromotions': 'لا توجد عروض ترويجية لهذا المتجر بعد.',
    'promotions.emptyCoupons': 'لا توجد كوبونات خصم لهذا المتجر بعد.',
    'promotions.emptyCampaigns': 'لا توجد حملات منصة نشطة حالياً.',
    'promotions.statusActive': 'نشط',
    'promotions.statusInactive': 'غير نشط',
    'promotions.activate': 'تفعيل',
    'promotions.deactivate': 'إيقاف',
    'promotions.loading': 'جاري التحميل...',
    'promotions.builderTitle': 'منشئ العرض الترويجي',
    'promotions.nameLabel': 'اسم العرض',
    'promotions.discountKindLabel': 'نوع الخصم',
    'promotions.kindPercentage': 'نسبة مئوية (%)',
    'promotions.kindFixedAmount': 'مبلغ ثابت (ج.م)',
    'promotions.kindBuyXGetY': 'اشترِ X واحصل على Y مجاناً (BOGO)',
    'promotions.kindMultiBuy': 'القطعة الثانية بخصم (Multi-Buy / 50%)',
    'promotions.stageLabel': 'مرحلة التطبيق',
    'promotions.stageItem': 'على مستوى المنتج',
    'promotions.stageBasket': 'على مستوى السلة',
    'promotions.stageShipping': 'على الشحن',
    'promotions.stackingGroupLabel': 'سياسة التجميع',
    'promotions.stackingExclusive': 'حصري (الأفضل فقط)',
    'promotions.stackingStackable': 'قابل للدمج',
    'promotions.priorityLabel': 'الأولوية',
    'promotions.percentageLabel': 'نسبة الخصم (%)',
    'promotions.amountEgpLabel': 'قيمة الخصم (ج.م)',
    'promotions.maxDiscountEgpLabel': 'الحد الأقصى للخصم (ج.م)',
    'promotions.minBasketEgpLabel': 'الحد الأدنى للسلة (ج.م)',
    'promotions.buyQuantityLabel': 'كمية الشراء (X)',
    'promotions.getQuantityLabel': 'الكمية المجانية / المخفضة (Y)',
    'promotions.budgetCapEgpLabel': 'سقف الميزانية (ج.م)',
    'promotions.startsAtLabel': 'تاريخ البدء',
    'promotions.endsAtLabel': 'تاريخ الانتهاء',
    'promotions.targetSkusLabel': 'معرّفات المنتجات المستهدفة (SKU IDs)',
    'promotions.targetSkusHint': 'افصل بين معرّفات SKU بفاصلة أو سطر جديد.',
    'promotions.allowsCouponStackingLabel':
      'السماح بدمج الكوبونات مع هذا العرض',
    'promotions.submitPromotion': 'حفظ وإطلاق العرض',
    'promotions.promotionCreated': 'تم إنشاء العرض الترويجي بنجاح.',
    'promotions.previewTitle': 'معاينة الخصم المباشرة',
    'promotions.previewUnitPriceLabel': 'سعر الوحدة التجريبي (ج.م)',
    'promotions.previewQuantityLabel': 'الكمية التجريبية',
    'promotions.previewOriginalTotal': 'الإجمالي قبل الخصم',
    'promotions.previewDiscountAmount': 'قيمة الخصم',
    'promotions.previewFinalTotal': 'الإجمالي بعد الخصم',
    'promotions.previewMinBasketNotMet':
      'لم يتم الوصول إلى الحد الأدنى للسلة في المعاينة.',
    'promotions.couponBuilderTitle': 'منشئ كوبون الخصم',
    'promotions.couponCodeLabel': 'كود الكوبون',
    'promotions.globalCapLabel': 'الحد الأقصى الإجمالي للاستخدام',
    'promotions.perUserLimitLabel': 'الحد الأقصى لكل مستخدم',
    'promotions.isStackableLabel': 'قابل للدمج مع العروض',
    'promotions.allowFlashSaleLabel': 'السماح على منتجات العروض الخاطفة',
    'promotions.submitCoupon': 'إنشاء الكوبون',
    'promotions.couponCreated': 'تم إنشاء الكوبون بنجاح.',
    'promotions.campaignsTitle': 'حملات المنصة المتاحة للانضمام',
    'promotions.campaignsSubtitle':
      'اختر حملة نشطة وحدد منتجات متجرك وميزانية البائع للانضمام.',
    'promotions.campaignWindow': 'فترة الحملة',
    'promotions.campaignFunding': 'التمويل',
    'promotions.joinCampaign': 'انضمام للحملة',
    'promotions.optInTitle': 'تخصيص الانضمام للحملة',
    'promotions.optInSubmit': 'تأكيد الانضمام للحملة',
    'promotions.optInCancel': 'إلغاء',
    'promotions.optInSuccess': 'تم الانضمام إلى الحملة بنجاح.',
    'promotions.validationStoreIdRequired': 'معرّف المتجر مطلوب.',
    'promotions.validationNameRequired': 'اسم العرض مطلوب.',
    'promotions.validationCodeRequired': 'كود الكوبون مطلوب.',
    'promotions.validationDateWindowInvalid':
      'يجب أن يكون تاريخ الانتهاء بعد تاريخ البدء.',
    'promotions.validationPercentageInvalid':
      'يجب أن تكون النسبة المئوية بين 1 و 100.',
    'promotions.validationAmountInvalid': 'يجب أن يكون المبلغ أكبر من صفر.',
    'promotions.validationBuyGetInvalid':
      'يجب أن تكون كميات الشراء والحصول أكبر من صفر.',
    'promotions.validationSkusRequired':
      'يجب تحديد معرّف منتج واحد (SKU) على الأقل.',
    'promotions.errorPlatformSubsidyNotPermitted':
      'غير مسموح بتمويل المنصة؛ يجب أن يكون التمويل من ميزانية البائع.',
    'promotions.errorUnauthorizedSkuScope':
      'أحد المنتجات المحددة (SKU) لا يتبع متجرك.',
    'promotions.errorCampaignWindowExceeded':
      'تواريخ العرض تتجاوز نافذة الحملة المسموح بها.',
    'promotions.errorGeneric': 'تعذر إتمام الطلب. يرجى التحقق من البيانات.',
  },
  en: {
    'promotions.pageTitle': 'Promotions, Coupons & Campaigns',
    'promotions.pageSubtitle':
      'Create store promotions, configure capped promo codes, and opt into platform campaigns.',
    'promotions.storeIdLabel': 'Store ID',
    'promotions.storeIdPlaceholder': 'Enter your store UUID',
    'promotions.loadStoreData': 'Refresh List',
    'promotions.tabList': 'Promotions & Coupons',
    'promotions.tabCreatePromotion': 'Create Promotion',
    'promotions.tabCreateCoupon': 'Create Coupon',
    'promotions.tabCampaigns': 'Platform Campaigns',
    'promotions.activePromotionsTitle': 'Store Promotions',
    'promotions.activeCouponsTitle': 'Store Coupons',
    'promotions.emptyPromotions':
      'No promotions configured for this store yet.',
    'promotions.emptyCoupons': 'No coupons configured for this store yet.',
    'promotions.emptyCampaigns': 'No active platform campaigns right now.',
    'promotions.statusActive': 'Active',
    'promotions.statusInactive': 'Inactive',
    'promotions.activate': 'Activate',
    'promotions.deactivate': 'Deactivate',
    'promotions.loading': 'Loading...',
    'promotions.builderTitle': 'Promotion Builder',
    'promotions.nameLabel': 'Promotion Name',
    'promotions.discountKindLabel': 'Discount Kind',
    'promotions.kindPercentage': 'Percentage (%)',
    'promotions.kindFixedAmount': 'Fixed Amount (EGP)',
    'promotions.kindBuyXGetY': 'Buy X Get Y Free (BOGO)',
    'promotions.kindMultiBuy': '2nd Item at % Off (Multi-Buy)',
    'promotions.stageLabel': 'Application Stage',
    'promotions.stageItem': 'Item Level',
    'promotions.stageBasket': 'Basket Level',
    'promotions.stageShipping': 'Shipping Level',
    'promotions.stackingGroupLabel': 'Stacking Group',
    'promotions.stackingExclusive': 'Exclusive (best wins)',
    'promotions.stackingStackable': 'Stackable',
    'promotions.priorityLabel': 'Priority',
    'promotions.percentageLabel': 'Discount Percentage (%)',
    'promotions.amountEgpLabel': 'Discount Amount (EGP)',
    'promotions.maxDiscountEgpLabel': 'Max Discount Cap (EGP)',
    'promotions.minBasketEgpLabel': 'Minimum Basket (EGP)',
    'promotions.buyQuantityLabel': 'Buy Quantity (X)',
    'promotions.getQuantityLabel': 'Get Quantity (Y)',
    'promotions.budgetCapEgpLabel': 'Budget Cap (EGP)',
    'promotions.startsAtLabel': 'Starts At',
    'promotions.endsAtLabel': 'Ends At',
    'promotions.targetSkusLabel': 'Target Store SKU IDs',
    'promotions.targetSkusHint': 'Separate SKU UUIDs with commas or newlines.',
    'promotions.allowsCouponStackingLabel':
      'Allow coupon stacking with this promotion',
    'promotions.submitPromotion': 'Create Promotion',
    'promotions.promotionCreated': 'Promotion created successfully.',
    'promotions.previewTitle': 'Live Discount Preview',
    'promotions.previewUnitPriceLabel': 'Sample Unit Price (EGP)',
    'promotions.previewQuantityLabel': 'Sample Quantity',
    'promotions.previewOriginalTotal': 'Original Total',
    'promotions.previewDiscountAmount': 'Estimated Discount',
    'promotions.previewFinalTotal': 'Final Total',
    'promotions.previewMinBasketNotMet':
      'Sample basket is below the minimum basket threshold.',
    'promotions.couponBuilderTitle': 'Coupon Builder',
    'promotions.couponCodeLabel': 'Promo Code',
    'promotions.globalCapLabel': 'Global Redemption Cap',
    'promotions.perUserLimitLabel': 'Per-User Limit',
    'promotions.isStackableLabel': 'Stackable with promotions',
    'promotions.allowFlashSaleLabel': 'Allow on flash-sale items',
    'promotions.submitCoupon': 'Create Coupon',
    'promotions.couponCreated': 'Coupon created successfully.',
    'promotions.campaignsTitle': 'Active Platform Campaigns',
    'promotions.campaignsSubtitle':
      'Select an active platform campaign, choose your store SKUs, and set your vendor budget to join.',
    'promotions.campaignWindow': 'Campaign Window',
    'promotions.campaignFunding': 'Funding',
    'promotions.joinCampaign': 'Join Campaign',
    'promotions.optInTitle': 'Opt-In Configuration',
    'promotions.optInSubmit': 'Confirm Opt-In',
    'promotions.optInCancel': 'Cancel',
    'promotions.optInSuccess': 'Opted into platform campaign successfully.',
    'promotions.validationStoreIdRequired': 'Store ID is required.',
    'promotions.validationNameRequired': 'Promotion name is required.',
    'promotions.validationCodeRequired': 'Coupon code is required.',
    'promotions.validationDateWindowInvalid':
      'End date must be after start date.',
    'promotions.validationPercentageInvalid':
      'Percentage must be between 1 and 100.',
    'promotions.validationAmountInvalid': 'Amount must be greater than zero.',
    'promotions.validationBuyGetInvalid':
      'Buy and Get quantities must be greater than zero.',
    'promotions.validationSkusRequired':
      'At least one store SKU ID is required.',
    'promotions.errorPlatformSubsidyNotPermitted':
      'Platform subsidy is not permitted; promotion must be vendor-funded.',
    'promotions.errorUnauthorizedSkuScope':
      'One or more selected SKUs do not belong to your store.',
    'promotions.errorCampaignWindowExceeded':
      'Promotion dates exceed the allowed platform campaign window.',
    'promotions.errorGeneric':
      'Unable to complete the request. Please review the form.',
  },
};
