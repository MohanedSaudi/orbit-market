import { SupportedLocale } from '@orbit-web/shared/i18n';

export type TierPlanTranslationKey =
  | 'tierPlan.title'
  | 'tierPlan.subtitle'
  | 'tierPlan.storeIdLabel'
  | 'tierPlan.loadAction'
  | 'tierPlan.refreshAction'
  | 'tierPlan.loading'
  | 'tierPlan.storeIdInvalid'
  | 'tierPlan.errorFallback'
  | 'tierPlan.currentTierLabel'
  | 'tierPlan.tierBronze'
  | 'tierPlan.tierSilver'
  | 'tierPlan.tierGold'
  | 'tierPlan.graceTitle'
  | 'tierPlan.graceMessage'
  | 'tierPlan.graceEndsLabel'
  | 'tierPlan.kpiTitle'
  | 'tierPlan.kpiWindow'
  | 'tierPlan.colMetric'
  | 'tierPlan.colCurrent'
  | 'tierPlan.colSilver'
  | 'tierPlan.colGold'
  | 'tierPlan.colStatus'
  | 'tierPlan.metricOrders'
  | 'tierPlan.metricRating'
  | 'tierPlan.metricCancellation'
  | 'tierPlan.metricLateShipment'
  | 'tierPlan.metricFaultyReturn'
  | 'tierPlan.statusGoldMet'
  | 'tierPlan.statusSilverMet'
  | 'tierPlan.statusBelowSilver'
  | 'tierPlan.planTitle'
  | 'tierPlan.planFree'
  | 'tierPlan.planPro'
  | 'tierPlan.planActiveBadge'
  | 'tierPlan.planMonthlyFee'
  | 'tierPlan.planPeriodEnds'
  | 'tierPlan.planReductionLabel'
  | 'tierPlan.subscribeProAction'
  | 'tierPlan.subscribingPro'
  | 'tierPlan.subscribeSuccess'
  | 'tierPlan.commissionTitle'
  | 'tierPlan.commissionFormulaLabel'
  | 'tierPlan.commissionFormulaText'
  | 'tierPlan.commissionBaseRate'
  | 'tierPlan.commissionTierReduction'
  | 'tierPlan.commissionPlanReduction'
  | 'tierPlan.commissionGlobalFloor'
  | 'tierPlan.commissionEffectiveRate'
  | 'tierPlan.commissionWithProPreview';

const TRANSLATIONS: Record<
  SupportedLocale,
  Record<TierPlanTranslationKey, string>
> = {
  'ar-EG': {
    'tierPlan.title': 'الأداء والباقة',
    'tierPlan.subtitle':
      'مؤشرات الأداء لآخر 90 يومًا مقارنة بحدود الفئة الفضية والذهبية، وتنبيه فترة السماح، وباقة الاحترافية.',
    'tierPlan.storeIdLabel': 'معرّف المتجر (UUID)',
    'tierPlan.loadAction': 'تحميل البيانات',
    'tierPlan.refreshAction': 'تحديث',
    'tierPlan.loading': 'جارٍ تحميل بيانات الأداء والباقة...',
    'tierPlan.storeIdInvalid': 'يرجى إدخال معرّف متجر صالح (UUID).',
    'tierPlan.errorFallback': 'تعذر تحميل بيانات الأداء والباقة.',
    'tierPlan.currentTierLabel': 'الفئة الحالية',
    'tierPlan.tierBronze': 'برونزي',
    'tierPlan.tierSilver': 'فضي',
    'tierPlan.tierGold': 'ذهبي',
    'tierPlan.graceTitle': 'تنبيه فترة السماح (شهر واحد)',
    'tierPlan.graceMessage':
      'تأهلت مؤشراتك الحالية لفئة أقل. ستنخفض فئتك إذا لم تستوفِ الشروط قبل انتهاء فترة السماح.',
    'tierPlan.graceEndsLabel': 'تنتهي فترة السماح في (UTC)',
    'tierPlan.kpiTitle': 'مؤشرات الأداء (90 يومًا)',
    'tierPlan.kpiWindow': 'نافذة التقييم',
    'tierPlan.colMetric': 'المؤشر',
    'tierPlan.colCurrent': 'القيمة الحالية',
    'tierPlan.colSilver': 'حد الفضي',
    'tierPlan.colGold': 'حد الذهبي',
    'tierPlan.colStatus': 'الحالة',
    'tierPlan.metricOrders': 'الطلبات المكتملة',
    'tierPlan.metricRating': 'متوسط التقييم',
    'tierPlan.metricCancellation': 'معدل الإلغاء',
    'tierPlan.metricLateShipment': 'معدل الشحن المتأخر',
    'tierPlan.metricFaultyReturn': 'معدل المرتجعات المعيبة',
    'tierPlan.statusGoldMet': 'مستوفي الذهبي',
    'tierPlan.statusSilverMet': 'مستوفي الفضي',
    'tierPlan.statusBelowSilver': 'أقل من الفضي',
    'tierPlan.planTitle': 'اشتراك الباقة',
    'tierPlan.planFree': 'الباقة المجانية',
    'tierPlan.planPro': 'باقة برو (Pro)',
    'tierPlan.planActiveBadge': 'الباقة النشطة',
    'tierPlan.planMonthlyFee': 'الرسوم الشهرية',
    'tierPlan.planPeriodEnds': 'تنتهي الفترة الحالية في (UTC)',
    'tierPlan.planReductionLabel': 'خصم عمولة الباقة',
    'tierPlan.subscribeProAction': 'الترقية إلى باقة برو',
    'tierPlan.subscribingPro': 'جارٍ التفعيل...',
    'tierPlan.subscribeSuccess': 'تم تفعيل باقة برو وتحديث خصم العمولة بنجاح.',
    'tierPlan.commissionTitle': 'معادلة العمولة الفعلية',
    'tierPlan.commissionFormulaLabel': 'المعادلة الدقيقة',
    'tierPlan.commissionFormulaText':
      'EffectiveRate = max(GlobalFloorRate, CategoryBaseRate - TierReductionRate - PlanReductionRate)',
    'tierPlan.commissionBaseRate': 'نسبة الفئة الأساسية (CategoryBaseRate)',
    'tierPlan.commissionTierReduction': 'خصم فئة الأداء (TierReductionRate)',
    'tierPlan.commissionPlanReduction': 'خصم الباقة (PlanReductionRate)',
    'tierPlan.commissionGlobalFloor': 'الحد الأدنى العام (GlobalFloorRate)',
    'tierPlan.commissionEffectiveRate': 'نسبة العمولة الفعلية (EffectiveRate)',
    'tierPlan.commissionWithProPreview': 'العمولة الفعلية المتوقعة مع باقة برو',
  },
  en: {
    'tierPlan.title': 'Performance & Plan',
    'tierPlan.subtitle':
      '90-day rolling KPIs against Silver and Gold thresholds, grace-month warning, and Pro plan commission reduction.',
    'tierPlan.storeIdLabel': 'Store ID (UUID)',
    'tierPlan.loadAction': 'Load Performance & Plan',
    'tierPlan.refreshAction': 'Refresh',
    'tierPlan.loading': 'Loading performance tier and plan details...',
    'tierPlan.storeIdInvalid': 'Please enter a valid Store ID (UUID).',
    'tierPlan.errorFallback': 'Could not load performance tier and plan.',
    'tierPlan.currentTierLabel': 'Current Tier',
    'tierPlan.tierBronze': 'Bronze',
    'tierPlan.tierSilver': 'Silver',
    'tierPlan.tierGold': 'Gold',
    'tierPlan.graceTitle': 'Downgrade Grace-Month Warning',
    'tierPlan.graceMessage':
      'Your latest 90-day KPIs qualify for a lower tier. Your current tier will downgrade if thresholds are not restored before the grace period ends.',
    'tierPlan.graceEndsLabel': 'Grace period ends (UTC)',
    'tierPlan.kpiTitle': '90-Day Rolling KPIs vs. Thresholds',
    'tierPlan.kpiWindow': 'Rolling window',
    'tierPlan.colMetric': 'KPI Metric',
    'tierPlan.colCurrent': 'Current (90d)',
    'tierPlan.colSilver': 'Silver Target',
    'tierPlan.colGold': 'Gold Target',
    'tierPlan.colStatus': 'Status',
    'tierPlan.metricOrders': 'Completed Orders',
    'tierPlan.metricRating': 'Average Rating',
    'tierPlan.metricCancellation': 'Cancellation Rate',
    'tierPlan.metricLateShipment': 'Late Shipment Rate',
    'tierPlan.metricFaultyReturn': 'Faulty Return Rate',
    'tierPlan.statusGoldMet': 'Meets Gold',
    'tierPlan.statusSilverMet': 'Meets Silver',
    'tierPlan.statusBelowSilver': 'Below Silver',
    'tierPlan.planTitle': 'Plan Subscription',
    'tierPlan.planFree': 'Free Plan',
    'tierPlan.planPro': 'Pro Plan',
    'tierPlan.planActiveBadge': 'Active Plan',
    'tierPlan.planMonthlyFee': 'Monthly Fee',
    'tierPlan.planPeriodEnds': 'Current period ends (UTC)',
    'tierPlan.planReductionLabel': 'Plan Commission Reduction',
    'tierPlan.subscribeProAction': 'Subscribe to Pro Plan',
    'tierPlan.subscribingPro': 'Subscribing...',
    'tierPlan.subscribeSuccess':
      'Pro plan activated and commission reduction updated.',
    'tierPlan.commissionTitle': 'Effective Commission Formula',
    'tierPlan.commissionFormulaLabel': 'Exact Formula',
    'tierPlan.commissionFormulaText':
      'EffectiveRate = max(GlobalFloorRate, CategoryBaseRate - TierReductionRate - PlanReductionRate)',
    'tierPlan.commissionBaseRate': 'Category Base Rate',
    'tierPlan.commissionTierReduction': 'Tier Reduction Rate',
    'tierPlan.commissionPlanReduction': 'Plan Reduction Rate',
    'tierPlan.commissionGlobalFloor': 'Global Floor Rate',
    'tierPlan.commissionEffectiveRate': 'Effective Commission Rate',
    'tierPlan.commissionWithProPreview': 'Projected Effective Rate with Pro',
  },
};

export function translateTierPlan(
  locale: SupportedLocale,
  key: TierPlanTranslationKey,
): string {
  return TRANSLATIONS[locale][key];
}
