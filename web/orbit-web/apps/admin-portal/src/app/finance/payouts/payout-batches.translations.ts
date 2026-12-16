import { SupportedLocale } from '@orbit-web/shared/i18n';

const PAYOUT_BATCHES_TRANSLATIONS = {
  en: {
    'payouts.title': 'Four-Eyes Payout Batch Review & Approval',
    'payouts.subtitle':
      'Review built vendor payout batches, verify distinct reviewer and approver identities, and approve with step-up MFA.',
    'payouts.backToFinance': 'Back to Finance Dashboard',
    'payouts.batchIdLabel': 'Payout Batch ID',
    'payouts.batchIdPlaceholder': 'Enter batch UUID',
    'payouts.loadBatch': 'Load batch',
    'payouts.refreshList': 'Refresh list',
    'payouts.batchesHeading': 'Payout Batches',
    'payouts.noBatches':
      'No payout batches loaded. Select a batch or enter a Batch ID to review.',
    'payouts.listUnavailable':
      'Batch list endpoint is not available yet; enter a Payout Batch ID directly to review or approve.',
    'payouts.identityAuditTitle': 'Four-Eyes Identity Check',
    'payouts.currentOfficer': 'Current Officer (You)',
    'payouts.builtBy': 'Built By',
    'payouts.reviewedBy': 'Reviewed By (First Eyes)',
    'payouts.approvedBy': 'Approved By (Second Eyes)',
    'payouts.unassigned': 'Pending',
    'payouts.systemJob': 'Scheduled Batch Job',
    'payouts.youBadge': 'You',
    'payouts.fourEyesWarning':
      'Four-eyes control active: you reviewed or built this batch, so another Finance officer must approve and dispatch it.',
    'payouts.fourEyesReady':
      'Distinct approver verified: you may approve this reviewed batch after step-up MFA.',
    'payouts.needsReviewHint':
      'Batch must be reviewed before a second officer can approve it.',
    'payouts.reviewBtn': 'Mark Reviewed',
    'payouts.approveBtn': 'Approve & Dispatch',
    'payouts.stepUpTitle': 'Step-up MFA verification required',
    'payouts.stepUpDetail':
      'Approving payout batches requires recent MFA verification (ACR 2). Complete verification and click Approve & Dispatch again.',
    'payouts.stepUpBtn': 'Verify MFA now',
    'payouts.dispatchSummary': 'Payout dispatch result',
    'payouts.sentCount': 'Sent lines',
    'payouts.failedCount': 'Failed lines',
    'payouts.alreadyProcessed': 'Already processed',
    'payouts.yes': 'Yes',
    'payouts.no': 'No',
    'payouts.status': 'Status',
    'payouts.totalAmount': 'Total Amount',
    'payouts.idempotencyKey': 'Idempotency Key',
    'payouts.linesHeading': 'Payout Lines',
    'payouts.vendorId': 'Vendor ID',
    'payouts.maskedIban': 'IBAN',
    'payouts.amount': 'Amount',
    'payouts.bankRef': 'Bank Ref / Failure',
    'payouts.invalidBatchId': 'Enter a valid payout batch UUID.',
    'payouts.errorFallback': 'Unable to complete payout batch operation.',
    'payouts.loading': 'Loading...',
  },
  'ar-EG': {
    'payouts.title': 'مراجعة واعتماد دفعات التحويل (الرقابة الثنائية)',
    'payouts.subtitle':
      'مراجعة دفعات مستحقات التجار، والتحقق من اختلاف المراجع عن المعتمد، والاعتماد عبر المصادقة المتقدمة.',
    'payouts.backToFinance': 'العودة إلى لوحة المالية',
    'payouts.batchIdLabel': 'معرف دفعة التحويل',
    'payouts.batchIdPlaceholder': 'أدخل معرف الدفعة UUID',
    'payouts.loadBatch': 'تحميل الدفعة',
    'payouts.refreshList': 'تحديث القائمة',
    'payouts.batchesHeading': 'دفعات التحويل',
    'payouts.noBatches':
      'لا توجد دفعات محملة. اختر دفعة أو أدخل معرف الدفعة للمراجعة.',
    'payouts.listUnavailable':
      'واجهة عرض قائمة الدفعات غير متاحة بعد؛ أدخل معرف الدفعة مباشرة للمراجعة أو الاعتماد.',
    'payouts.identityAuditTitle': 'التحقق من هوية الرقابة الثنائية',
    'payouts.currentOfficer': 'المسؤول الحالي (أنت)',
    'payouts.builtBy': 'منشئ الدفعة',
    'payouts.reviewedBy': 'المراجع (العين الأولى)',
    'payouts.approvedBy': 'المعتمد (العين الثانية)',
    'payouts.unassigned': 'قيد الانتظار',
    'payouts.systemJob': 'مهمة مجدولة',
    'payouts.youBadge': 'أنت',
    'payouts.fourEyesWarning':
      'الرقابة الثنائية مفعلة: قمت بمراجعة أو إنشاء هذه الدفعة، لذا يجب أن يعتمدها مسؤول مالي آخر.',
    'payouts.fourEyesReady':
      'تم التحقق من اختلاف الهوية: يمكنك اعتماد الدفعة بعد إتمام المصادقة المتقدمة.',
    'payouts.needsReviewHint':
      'يجب مراجعة الدفعة أولاً قبل أن يتمكن مسؤول آخر من اعتمادها.',
    'payouts.reviewBtn': 'تأكيد المراجعة',
    'payouts.approveBtn': 'اعتماد وإرسال التحويلات',
    'payouts.stepUpTitle': 'مطلوب مصادقة متقدمة (Step-up MFA)',
    'payouts.stepUpDetail':
      'يتطلب اعتماد دفعات التحويل تحقق MFA حديثاً (ACR 2). أكمل التحقق ثم أعد الضغط على اعتماد وإرسال.',
    'payouts.stepUpBtn': 'إجراء التحقق الآن',
    'payouts.dispatchSummary': 'نتيجة إرسال التحويلات',
    'payouts.sentCount': 'التحويلات المرسلة',
    'payouts.failedCount': 'التحويلات الفاشلة',
    'payouts.alreadyProcessed': 'معالجة مسبقة',
    'payouts.yes': 'نعم',
    'payouts.no': 'لا',
    'payouts.status': 'الحالة',
    'payouts.totalAmount': 'الإجمالي',
    'payouts.idempotencyKey': 'مفتاح التكرار',
    'payouts.linesHeading': 'بنود التحويل',
    'payouts.vendorId': 'معرف التاجر',
    'payouts.maskedIban': 'رقم الآيبان',
    'payouts.amount': 'المبلغ',
    'payouts.bankRef': 'مرجع البنك / السبب',
    'payouts.invalidBatchId': 'يرجى إدخال معرف دفعة UUID صالح.',
    'payouts.errorFallback': 'تعذر تنفيذ العملية على دفعة التحويل.',
    'payouts.loading': 'جارٍ التحميل...',
  },
} as const;

export type PayoutBatchesTranslationKey =
  keyof (typeof PAYOUT_BATCHES_TRANSLATIONS)['en'];

export function translatePayoutBatches(
  locale: SupportedLocale,
  key: PayoutBatchesTranslationKey,
): string {
  return PAYOUT_BATCHES_TRANSLATIONS[locale][key];
}
