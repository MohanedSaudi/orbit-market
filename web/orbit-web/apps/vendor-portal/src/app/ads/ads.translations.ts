import { SupportedLocale } from '@orbit-web/shared/i18n';

export type AdsTranslationKey =
  | 'ads.title'
  | 'ads.subtitle'
  | 'ads.storeIdLabel'
  | 'ads.loadAction'
  | 'ads.refreshAction'
  | 'ads.loading'
  | 'ads.storeIdInvalid'
  | 'ads.errorFallback'
  | 'ads.tabWallet'
  | 'ads.tabPlacements'
  | 'ads.tabCampaigns'
  | 'ads.walletLowBadge'
  | 'ads.walletBalanceLabel'
  | 'ads.walletThresholdLabel'
  | 'ads.walletUpdatedLabel'
  | 'ads.exhaustedSummaryLabel'
  | 'ads.budgetExhaustedBadge'
  | 'ads.topUpTitle'
  | 'ads.topUpAmountLabel'
  | 'ads.paymentMethodLabel'
  | 'ads.methodCard'
  | 'ads.methodMeeza'
  | 'ads.methodWallet'
  | 'ads.methodFawry'
  | 'ads.topUpAction'
  | 'ads.topUpSuccess'
  | 'ads.topUpRedirectNotice'
  | 'ads.topUpRedirectAction'
  | 'ads.transferTitle'
  | 'ads.transferAmountLabel'
  | 'ads.transferAction'
  | 'ads.transferSuccess'
  | 'ads.ledgerTitle'
  | 'ads.ledgerEmpty'
  | 'ads.colDirection'
  | 'ads.colKind'
  | 'ads.colAmount'
  | 'ads.colBalanceAfter'
  | 'ads.colReference'
  | 'ads.colOccurredAt'
  | 'ads.amountInvalid'
  | 'ads.placementsTitle'
  | 'ads.slotLabel'
  | 'ads.slotRateLabel'
  | 'ads.slotDurationLabel'
  | 'ads.prevMonth'
  | 'ads.nextMonth'
  | 'ads.legendAvailable'
  | 'ads.legendBooked'
  | 'ads.legendSelected'
  | 'ads.startDateLabel'
  | 'ads.endDateLabel'
  | 'ads.creativeUrlLabel'
  | 'ads.creativeUrlInvalid'
  | 'ads.estimatedFeeLabel'
  | 'ads.daysUnit'
  | 'ads.bookAction'
  | 'ads.bookingSuccess'
  | 'ads.bookingInvalidRange'
  | 'ads.bookingBelowMin'
  | 'ads.bookingAboveMax'
  | 'ads.bookingOverlap'
  | 'ads.bookingsTitle'
  | 'ads.bookingsEmpty'
  | 'ads.colPeriod'
  | 'ads.colFee'
  | 'ads.colStatus'
  | 'ads.colActions'
  | 'ads.cancelAction'
  | 'ads.cancelSuccess'
  | 'ads.statusBooked'
  | 'ads.statusActive'
  | 'ads.statusExpired'
  | 'ads.statusCancelled'
  | 'ads.campaignsTitle'
  | 'ads.campaignsEmpty'
  | 'ads.createCampaignTitle'
  | 'ads.campaignNameLabel'
  | 'ads.maxCpcLabel'
  | 'ads.dailyBudgetLabel'
  | 'ads.targetProductLabel'
  | 'ads.createCampaignAction'
  | 'ads.campaignCreated'
  | 'ads.campaignNameInvalid'
  | 'ads.colCampaign'
  | 'ads.colMaxCpc'
  | 'ads.colDailyBudget'
  | 'ads.colPerformance'
  | 'ads.colCtrRoas'
  | 'ads.editControlsAction'
  | 'ads.saveControlsAction'
  | 'ads.controlsUpdated'
  | 'ads.activateAction'
  | 'ads.pauseAction'
  | 'ads.statusUpdated'
  | 'ads.statusDraft'
  | 'ads.statusPaused'
  | 'ads.statusEnded'
  | 'ads.impressionsLabel'
  | 'ads.clicksLabel'
  | 'ads.conversionsLabel';

const TRANSLATIONS: Record<
  SupportedLocale,
  Record<AdsTranslationKey, string>
> = {
  'ar-EG': {
    'ads.title': 'مدير الإعلانات',
    'ads.subtitle':
      'إدارة محفظة الإعلانات، وحجز المساحات الثابتة عبر التقويم، وحملات الدفع مقابل النقرة ومؤشرات الأداء.',
    'ads.storeIdLabel': 'معرّف المتجر (UUID)',
    'ads.loadAction': 'تحميل البيانات',
    'ads.refreshAction': 'تحديث',
    'ads.loading': 'جارٍ تحميل بيانات الإعلانات...',
    'ads.storeIdInvalid': 'يرجى إدخال معرّف متجر صالح (UUID).',
    'ads.errorFallback': 'تعذر تنفيذ الطلب. يرجى المحاولة مرة أخرى.',
    'ads.tabWallet': 'المحفظة',
    'ads.tabPlacements': 'المساحات الثابتة',
    'ads.tabCampaigns': 'حملات PPC',
    'ads.walletLowBadge': 'الرصيد منخفض',
    'ads.walletBalanceLabel': 'رصيد محفظة الإعلانات',
    'ads.walletThresholdLabel': 'حد التنبيه للرصيد',
    'ads.walletUpdatedLabel': 'آخر تحديث (UTC)',
    'ads.exhaustedSummaryLabel': 'حملات نفدت ميزانيتها',
    'ads.budgetExhaustedBadge': 'نفدت الميزانية',
    'ads.topUpTitle': 'شحن المحفظة',
    'ads.topUpAmountLabel': 'المبلغ',
    'ads.paymentMethodLabel': 'وسيلة الدفع',
    'ads.methodCard': 'بطاقة بنكية',
    'ads.methodMeeza': 'ميزة',
    'ads.methodWallet': 'محفظة إلكترونية',
    'ads.methodFawry': 'فوري',
    'ads.topUpAction': 'إرسال طلب الشحن',
    'ads.topUpSuccess': 'تم إنشاء عملية شحن المحفظة بنجاح.',
    'ads.topUpRedirectNotice':
      'أكمل عملية الدفع عبر بوابة مزود الدفع لإضافة الرصيد.',
    'ads.topUpRedirectAction': 'الانتقال إلى بوابة الدفع',
    'ads.transferTitle': 'تحويل من رصيد المبيعات',
    'ads.transferAmountLabel': 'مبلغ التحويل',
    'ads.transferAction': 'تحويل الآن',
    'ads.transferSuccess': 'تم تحويل الرصيد إلى محفظة الإعلانات بنجاح.',
    'ads.ledgerTitle': 'حركات المحفظة الأخيرة',
    'ads.ledgerEmpty': 'لا توجد حركات مسجلة بعد.',
    'ads.colDirection': 'الاتجاه',
    'ads.colKind': 'النوع',
    'ads.colAmount': 'المبلغ',
    'ads.colBalanceAfter': 'الرصيد بعد العملية',
    'ads.colReference': 'المرجع',
    'ads.colOccurredAt': 'التاريخ (UTC)',
    'ads.amountInvalid': 'يرجى إدخال مبلغ موجب صالح.',
    'ads.placementsTitle': 'تقويم حجز المساحات الثابتة',
    'ads.slotLabel': 'المساحة الإعلانية',
    'ads.slotRateLabel': 'السعر اليومي',
    'ads.slotDurationLabel': 'المدة المسموحة',
    'ads.prevMonth': 'الشهر السابق',
    'ads.nextMonth': 'الشهر التالي',
    'ads.legendAvailable': 'متاح',
    'ads.legendBooked': 'محجوز',
    'ads.legendSelected': 'محدد',
    'ads.startDateLabel': 'تاريخ البداية',
    'ads.endDateLabel': 'تاريخ النهاية',
    'ads.creativeUrlLabel': 'رابط التصميم الإعلاني (اختياري)',
    'ads.creativeUrlInvalid': 'يجب ألا يتجاوز رابط التصميم 512 حرفًا.',
    'ads.estimatedFeeLabel': 'التكلفة التقديرية',
    'ads.daysUnit': 'يوم',
    'ads.bookAction': 'تأكيد الحجز',
    'ads.bookingSuccess': 'تم حجز المساحة الإعلانية بنجاح.',
    'ads.bookingInvalidRange':
      'تاريخ النهاية يجب أن يكون بعد أو يساوي البداية.',
    'ads.bookingBelowMin': 'المدة أقل من الحد الأدنى المسموح.',
    'ads.bookingAboveMax': 'المدة تتجاوز الحد الأقصى المسموح.',
    'ads.bookingOverlap': 'الفترة المحددة تتعارض مع حجز قائم.',
    'ads.bookingsTitle': 'حجوزاتك الحالية',
    'ads.bookingsEmpty': 'لا توجد حجوزات لهذا المتجر.',
    'ads.colPeriod': 'الفترة',
    'ads.colFee': 'التكلفة',
    'ads.colStatus': 'الحالة',
    'ads.colActions': 'إجراءات',
    'ads.cancelAction': 'إلغاء',
    'ads.cancelSuccess': 'تم إلغاء الحجز بنجاح.',
    'ads.statusBooked': 'محجوز',
    'ads.statusActive': 'نشط',
    'ads.statusExpired': 'منتهي',
    'ads.statusCancelled': 'ملغي',
    'ads.campaignsTitle': 'حملات الدفع مقابل النقرة (PPC)',
    'ads.campaignsEmpty': 'لا توجد حملات بعد.',
    'ads.createCampaignTitle': 'إنشاء حملة جديدة',
    'ads.campaignNameLabel': 'اسم الحملة',
    'ads.maxCpcLabel': 'أقصى سعر للنقرة (CPC)',
    'ads.dailyBudgetLabel': 'الميزانية اليومية',
    'ads.targetProductLabel': 'معرّف المنتج المستهدف (اختياري UUID)',
    'ads.createCampaignAction': 'إنشاء الحملة',
    'ads.campaignCreated': 'تم إنشاء الحملة بنجاح.',
    'ads.campaignNameInvalid': 'اسم الحملة مطلوب وبحد أقصى 120 حرفًا.',
    'ads.colCampaign': 'الحملة',
    'ads.colMaxCpc': 'أقصى نقرة',
    'ads.colDailyBudget': 'الميزانية اليومية',
    'ads.colPerformance': 'الأداء',
    'ads.colCtrRoas': 'CTR / ROAS',
    'ads.editControlsAction': 'تعديل',
    'ads.saveControlsAction': 'حفظ',
    'ads.controlsUpdated': 'تم تحديث سعر النقرة والميزانية بنجاح.',
    'ads.activateAction': 'تفعيل',
    'ads.pauseAction': 'إيقاف مؤقت',
    'ads.statusUpdated': 'تم تحديث حالة الحملة.',
    'ads.statusDraft': 'مسودة',
    'ads.statusPaused': 'موقوفة مؤقتًا',
    'ads.statusEnded': 'منتهية',
    'ads.impressionsLabel': 'ظهور',
    'ads.clicksLabel': 'نقرة',
    'ads.conversionsLabel': 'تحويل',
  },
  en: {
    'ads.title': 'Ads Manager',
    'ads.subtitle':
      'Manage your ad wallet, book fixed placement slots on the calendar, and control PPC campaigns & performance.',
    'ads.storeIdLabel': 'Store ID (UUID)',
    'ads.loadAction': 'Load Ads Manager',
    'ads.refreshAction': 'Refresh',
    'ads.loading': 'Loading ads workspace...',
    'ads.storeIdInvalid': 'Please enter a valid Store ID (UUID).',
    'ads.errorFallback': 'Could not complete the request. Please try again.',
    'ads.tabWallet': 'Wallet',
    'ads.tabPlacements': 'Fixed Placements',
    'ads.tabCampaigns': 'PPC Campaigns',
    'ads.walletLowBadge': 'Wallet Low',
    'ads.walletBalanceLabel': 'Ad Wallet Balance',
    'ads.walletThresholdLabel': 'Low-Balance Threshold',
    'ads.walletUpdatedLabel': 'Updated (UTC)',
    'ads.exhaustedSummaryLabel': 'Budget-Exhausted Campaigns',
    'ads.budgetExhaustedBadge': 'Budget Exhausted',
    'ads.topUpTitle': 'Top Up Wallet',
    'ads.topUpAmountLabel': 'Amount',
    'ads.paymentMethodLabel': 'Payment Method',
    'ads.methodCard': 'Card',
    'ads.methodMeeza': 'Meeza',
    'ads.methodWallet': 'Mobile Wallet',
    'ads.methodFawry': 'Fawry',
    'ads.topUpAction': 'Submit Top-Up',
    'ads.topUpSuccess': 'Wallet top-up initiated successfully.',
    'ads.topUpRedirectNotice':
      'Continue to the payment provider to complete your wallet top-up.',
    'ads.topUpRedirectAction': 'Proceed to Payment',
    'ads.transferTitle': 'Transfer from Sales Balance',
    'ads.transferAmountLabel': 'Transfer Amount',
    'ads.transferAction': 'Transfer Now',
    'ads.transferSuccess': 'Funds transferred to your ad wallet.',
    'ads.ledgerTitle': 'Recent Wallet Entries',
    'ads.ledgerEmpty': 'No wallet entries recorded yet.',
    'ads.colDirection': 'Direction',
    'ads.colKind': 'Kind',
    'ads.colAmount': 'Amount',
    'ads.colBalanceAfter': 'Balance After',
    'ads.colReference': 'Reference',
    'ads.colOccurredAt': 'Occurred (UTC)',
    'ads.amountInvalid': 'Please enter a valid positive amount.',
    'ads.placementsTitle': 'Fixed Placement Calendar',
    'ads.slotLabel': 'Placement Slot',
    'ads.slotRateLabel': 'Daily Rate',
    'ads.slotDurationLabel': 'Allowed Duration',
    'ads.prevMonth': 'Previous Month',
    'ads.nextMonth': 'Next Month',
    'ads.legendAvailable': 'Available',
    'ads.legendBooked': 'Booked',
    'ads.legendSelected': 'Selected',
    'ads.startDateLabel': 'Start Date',
    'ads.endDateLabel': 'End Date',
    'ads.creativeUrlLabel': 'Creative URL (optional)',
    'ads.creativeUrlInvalid': 'Creative URL must be 512 characters or fewer.',
    'ads.estimatedFeeLabel': 'Estimated Fee',
    'ads.daysUnit': 'days',
    'ads.bookAction': 'Book Slot',
    'ads.bookingSuccess': 'Placement slot booked successfully.',
    'ads.bookingInvalidRange': 'End date must be on or after start date.',
    'ads.bookingBelowMin': 'Duration is below the slot minimum.',
    'ads.bookingAboveMax': 'Duration exceeds the slot maximum.',
    'ads.bookingOverlap': 'Selected dates overlap an existing booking.',
    'ads.bookingsTitle': 'Existing Bookings',
    'ads.bookingsEmpty': 'No bookings for this store yet.',
    'ads.colPeriod': 'Period',
    'ads.colFee': 'Fee',
    'ads.colStatus': 'Status',
    'ads.colActions': 'Actions',
    'ads.cancelAction': 'Cancel',
    'ads.cancelSuccess': 'Placement booking cancelled.',
    'ads.statusBooked': 'Booked',
    'ads.statusActive': 'Active',
    'ads.statusExpired': 'Expired',
    'ads.statusCancelled': 'Cancelled',
    'ads.campaignsTitle': 'PPC Campaigns',
    'ads.campaignsEmpty': 'No campaigns created yet.',
    'ads.createCampaignTitle': 'Create PPC Campaign',
    'ads.campaignNameLabel': 'Campaign Name',
    'ads.maxCpcLabel': 'Max CPC Bid',
    'ads.dailyBudgetLabel': 'Daily Budget',
    'ads.targetProductLabel': 'Target Product ID (optional UUID)',
    'ads.createCampaignAction': 'Create Campaign',
    'ads.campaignCreated': 'Campaign created successfully.',
    'ads.campaignNameInvalid':
      'Campaign name is required (max 120 characters).',
    'ads.colCampaign': 'Campaign',
    'ads.colMaxCpc': 'Max CPC',
    'ads.colDailyBudget': 'Daily Budget',
    'ads.colPerformance': 'Performance',
    'ads.colCtrRoas': 'CTR / ROAS',
    'ads.editControlsAction': 'Edit',
    'ads.saveControlsAction': 'Save',
    'ads.controlsUpdated': 'Campaign bid and budget updated.',
    'ads.activateAction': 'Activate',
    'ads.pauseAction': 'Pause',
    'ads.statusUpdated': 'Campaign status updated.',
    'ads.statusDraft': 'Draft',
    'ads.statusPaused': 'Paused',
    'ads.statusEnded': 'Ended',
    'ads.impressionsLabel': 'imp',
    'ads.clicksLabel': 'clicks',
    'ads.conversionsLabel': 'conv',
  },
};

export function translateAds(
  locale: SupportedLocale,
  key: AdsTranslationKey,
): string {
  return TRANSLATIONS[locale][key];
}
