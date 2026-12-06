import { SupportedLocale } from '@orbit-web/shared/i18n';

export type VendorDashboardTranslationKey =
  | 'dashboard.title'
  | 'dashboard.subtitle'
  | 'dashboard.storeIdLabel'
  | 'dashboard.currencyLabel'
  | 'dashboard.fromDateLabel'
  | 'dashboard.toDateLabel'
  | 'dashboard.loadAction'
  | 'dashboard.refreshAction'
  | 'dashboard.manageBankLink'
  | 'dashboard.loading'
  | 'dashboard.asOfLabel'
  | 'dashboard.freshBadge'
  | 'dashboard.staleBadge'
  | 'dashboard.todaySalesTitle'
  | 'dashboard.periodSalesTitle'
  | 'dashboard.payoutForecastTitle'
  | 'dashboard.grossSales'
  | 'dashboard.netSales'
  | 'dashboard.commission'
  | 'dashboard.ordersCompleted'
  | 'dashboard.availableForPayout'
  | 'dashboard.pendingEscrow'
  | 'dashboard.projectedNextPayout'
  | 'dashboard.balanceAsOf'
  | 'dashboard.dailySalesTitle'
  | 'dashboard.colDate'
  | 'dashboard.colOrders'
  | 'dashboard.colGross'
  | 'dashboard.colNet'
  | 'dashboard.emptyDaily'
  | 'dashboard.storeIdInvalid'
  | 'dashboard.errorFallback';

const TRANSLATIONS: Record<
  SupportedLocale,
  Record<VendorDashboardTranslationKey, string>
> = {
  'ar-EG': {
    'dashboard.title': 'لوحة مبيعات البائع',
    'dashboard.subtitle': 'ملخص المبيعات وتوقع التحويل المالي حسب آخر تحديث.',
    'dashboard.storeIdLabel': 'معرّف المتجر (UUID)',
    'dashboard.currencyLabel': 'العملة',
    'dashboard.fromDateLabel': 'من تاريخ',
    'dashboard.toDateLabel': 'إلى تاريخ',
    'dashboard.loadAction': 'تحميل اللوحة',
    'dashboard.refreshAction': 'تحديث البيانات',
    'dashboard.manageBankLink': 'إدارة الحساب البنكي',
    'dashboard.loading': 'جارٍ تحميل بيانات اللوحة...',
    'dashboard.asOfLabel': 'آخر تحديث للبيانات (UTC)',
    'dashboard.freshBadge': 'محدث',
    'dashboard.staleBadge': 'تحديث متأخر',
    'dashboard.todaySalesTitle': 'مبيعات اليوم',
    'dashboard.periodSalesTitle': 'مبيعات الفترة',
    'dashboard.payoutForecastTitle': 'توقع التحويل',
    'dashboard.grossSales': 'إجمالي المبيعات',
    'dashboard.netSales': 'صافي المبيعات',
    'dashboard.commission': 'العمولة',
    'dashboard.ordersCompleted': 'الطلبات المكتملة',
    'dashboard.availableForPayout': 'متاح للتحويل',
    'dashboard.pendingEscrow': 'في الضمان المعلق',
    'dashboard.projectedNextPayout': 'التحويل القادم المتوقع',
    'dashboard.balanceAsOf': 'رصيد حتى (UTC)',
    'dashboard.dailySalesTitle': 'تفصيل المبيعات اليومية',
    'dashboard.colDate': 'التاريخ',
    'dashboard.colOrders': 'الطلبات',
    'dashboard.colGross': 'الإجمالي',
    'dashboard.colNet': 'الصافي',
    'dashboard.emptyDaily': 'لا توجد مبيعات في هذه الفترة.',
    'dashboard.storeIdInvalid': 'أدخل معرّف متجر صالح بصيغة UUID.',
    'dashboard.errorFallback': 'تعذر تحميل لوحة مبيعات البائع.',
  },
  en: {
    'dashboard.title': 'Vendor Sales Dashboard',
    'dashboard.subtitle':
      'Live sales totals and payout forecast with data freshness.',
    'dashboard.storeIdLabel': 'Store ID (UUID)',
    'dashboard.currencyLabel': 'Currency',
    'dashboard.fromDateLabel': 'From date',
    'dashboard.toDateLabel': 'To date',
    'dashboard.loadAction': 'Load dashboard',
    'dashboard.refreshAction': 'Refresh',
    'dashboard.manageBankLink': 'Manage bank details',
    'dashboard.loading': 'Loading vendor dashboard...',
    'dashboard.asOfLabel': 'Data as of (UTC)',
    'dashboard.freshBadge': 'Fresh',
    'dashboard.staleBadge': 'Stale',
    'dashboard.todaySalesTitle': "Today's Sales",
    'dashboard.periodSalesTitle': 'Period Sales',
    'dashboard.payoutForecastTitle': 'Payout Forecast',
    'dashboard.grossSales': 'Gross sales',
    'dashboard.netSales': 'Net sales',
    'dashboard.commission': 'Commission',
    'dashboard.ordersCompleted': 'Completed orders',
    'dashboard.availableForPayout': 'Available for payout',
    'dashboard.pendingEscrow': 'Pending escrow',
    'dashboard.projectedNextPayout': 'Projected next payout',
    'dashboard.balanceAsOf': 'Balance as of (UTC)',
    'dashboard.dailySalesTitle': 'Daily Sales Breakdown',
    'dashboard.colDate': 'Date',
    'dashboard.colOrders': 'Orders',
    'dashboard.colGross': 'Gross',
    'dashboard.colNet': 'Net',
    'dashboard.emptyDaily': 'No sales recorded for this period.',
    'dashboard.storeIdInvalid': 'Enter a valid store UUID.',
    'dashboard.errorFallback': 'Unable to load the vendor dashboard.',
  },
};

export function translateVendorDashboard(
  locale: SupportedLocale,
  key: VendorDashboardTranslationKey,
): string {
  return TRANSLATIONS[locale][key];
}
