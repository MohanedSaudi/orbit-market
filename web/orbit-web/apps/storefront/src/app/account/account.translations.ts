import { SupportedLocale } from '@orbit-web/shared/i18n';

export type AccountTranslationKey =
  | 'nav.label'
  | 'nav.cart'
  | 'nav.orders'
  | 'nav.returns'
  | 'nav.account'
  | 'nav.sessions'
  | 'nav.signIn'
  | 'nav.signOut'
  | 'login.title'
  | 'login.subtitle'
  | 'login.signInAction'
  | 'login.registerAction'
  | 'login.verificationHint'
  | 'profile.title'
  | 'profile.loading'
  | 'profile.loadError'
  | 'profile.displayName'
  | 'profile.email'
  | 'profile.phone'
  | 'profile.notProvided'
  | 'profile.accountStatus'
  | 'profile.statusActive'
  | 'profile.statusSuspended'
  | 'profile.statusPending'
  | 'profile.emailStatus'
  | 'profile.emailVerified'
  | 'profile.emailUnverified'
  | 'profile.checkoutBlockedNotice'
  | 'profile.securityHeading'
  | 'profile.mfaDescription'
  | 'profile.mfaSetupLink'
  | 'profile.manageSessionsLink'
  | 'profile.signOutAction'
  | 'profile.retryAction'
  | 'sessions.title'
  | 'sessions.subtitle'
  | 'sessions.loading'
  | 'sessions.loadError'
  | 'sessions.empty'
  | 'sessions.currentBadge'
  | 'sessions.unknownDevice'
  | 'sessions.ipLabel'
  | 'sessions.startedLabel'
  | 'sessions.expiresLabel'
  | 'sessions.statusLabel'
  | 'sessions.statusActive'
  | 'sessions.statusRevoked'
  | 'sessions.revokeAction'
  | 'sessions.revokingAction'
  | 'sessions.revokeAllAction'
  | 'sessions.revokingAllAction'
  | 'sessions.revokedSuccess'
  | 'sessions.revokedAllSuccess'
  | 'sessions.revokeError'
  | 'sessions.backToAccount'
  | 'sessions.retryAction';

export const ACCOUNT_TRANSLATIONS: Record<
  SupportedLocale,
  Record<AccountTranslationKey, string>
> = {
  'ar-EG': {
    'nav.label': 'التنقل في الحساب',
    'nav.cart': 'سلة التسوق',
    'nav.orders': 'طلباتي',
    'nav.returns': 'المرتجعات',
    'nav.account': 'حسابي',
    'nav.sessions': 'الجلسات النشطة',
    'nav.signIn': 'تسجيل الدخول',
    'nav.signOut': 'تسجيل الخروج',
    'login.title': 'تسجيل الدخول أو إنشاء حساب',
    'login.subtitle':
      'تتم المصادقة بأمان عبر خادم أوربت دون تخزين أي رموز دخول في المتصفح.',
    'login.signInAction': 'تسجيل الدخول بحساب أوربت',
    'login.registerAction': 'إنشاء حساب جديد',
    'login.verificationHint':
      'بعد إنشاء الحساب، يرجى تأكيد بريدك الإلكتروني لتفعيل إتمام الطلبات.',
    'profile.title': 'الملف الشخصي والأمان',
    'profile.loading': 'جاري تحميل بيانات الحساب...',
    'profile.loadError':
      'تعذر تحميل بيانات الحساب حالياً. يرجى المحاولة مرة أخرى.',
    'profile.displayName': 'الاسم',
    'profile.email': 'البريد الإلكتروني',
    'profile.phone': 'رقم الهاتف',
    'profile.notProvided': 'غير مضاف',
    'profile.accountStatus': 'حالة الحساب',
    'profile.statusActive': 'نشط',
    'profile.statusSuspended': 'موقوف',
    'profile.statusPending': 'قيد المراجعة',
    'profile.emailStatus': 'تأكيد البريد الإلكتروني',
    'profile.emailVerified': 'مؤكد',
    'profile.emailUnverified': 'غير مؤكد',
    'profile.checkoutBlockedNotice':
      'إتمام الطلبات متوقف حتى تقوم بتأكيد بريدك الإلكتروني.',
    'profile.securityHeading': 'أمان الحساب والمصادقة الثنائية',
    'profile.mfaDescription':
      'فعّل تطبيق المصادقة الثنائية أو مفتاح المرور لحماية حسابك والعمليات الحساسة.',
    'profile.mfaSetupLink': 'إعداد المصادقة الثنائية عبر حساب أوربت',
    'profile.manageSessionsLink': 'إدارة الجلسات النشطة',
    'profile.signOutAction': 'تسجيل الخروج',
    'profile.retryAction': 'إعادة المحاولة',
    'sessions.title': 'الجلسات النشطة',
    'sessions.subtitle':
      'راجع الأجهزة المسجل الدخول منها وأنهِ أي جلسة غير معروفة أو جهاز مفقود فوراً.',
    'sessions.loading': 'جاري تحميل الجلسات النشطة...',
    'sessions.loadError': 'تعذر تحميل الجلسات النشطة. يرجى المحاولة مرة أخرى.',
    'sessions.empty': 'لا توجد جلسات نشطة حالياً.',
    'sessions.currentBadge': 'الجلسة الحالية',
    'sessions.unknownDevice': 'جهاز غير معروف',
    'sessions.ipLabel': 'عنوان الشبكة',
    'sessions.startedLabel': 'بدأت في',
    'sessions.expiresLabel': 'تنتهي في',
    'sessions.statusLabel': 'الحالة',
    'sessions.statusActive': 'نشطة',
    'sessions.statusRevoked': 'ملغاة',
    'sessions.revokeAction': 'إنهاء الجلسة',
    'sessions.revokingAction': 'جاري الإنهاء...',
    'sessions.revokeAllAction': 'إنهاء جميع الجلسات',
    'sessions.revokingAllAction': 'جاري إنهاء الجميع...',
    'sessions.revokedSuccess': 'تم إنهاء الجلسة بنجاح.',
    'sessions.revokedAllSuccess': 'تم إنهاء جميع الجلسات بنجاح.',
    'sessions.revokeError': 'تعذر إنهاء الجلسة. يرجى المحاولة مجدداً.',
    'sessions.backToAccount': 'العودة إلى حسابي',
    'sessions.retryAction': 'إعادة المحاولة',
  },
  en: {
    'nav.label': 'Account navigation',
    'nav.cart': 'Cart',
    'nav.orders': 'My Orders',
    'nav.returns': 'Returns',
    'nav.account': 'My Account',
    'nav.sessions': 'Active Sessions',
    'nav.signIn': 'Sign In',
    'nav.signOut': 'Sign Out',
    'login.title': 'Sign in or create an account',
    'login.subtitle':
      'Authentication is handled securely through Orbit BFF with zero tokens stored in the browser.',
    'login.signInAction': 'Sign in with Orbit account',
    'login.registerAction': 'Create a new account',
    'login.verificationHint':
      'After registering, please verify your email address before placing orders.',
    'profile.title': 'Account Profile & Security',
    'profile.loading': 'Loading account details...',
    'profile.loadError':
      'Could not load account details right now. Please try again.',
    'profile.displayName': 'Display Name',
    'profile.email': 'Email Address',
    'profile.phone': 'Phone Number',
    'profile.notProvided': 'Not provided',
    'profile.accountStatus': 'Account Status',
    'profile.statusActive': 'Active',
    'profile.statusSuspended': 'Suspended',
    'profile.statusPending': 'Pending',
    'profile.emailStatus': 'Email Verification',
    'profile.emailVerified': 'Verified',
    'profile.emailUnverified': 'Not Verified',
    'profile.checkoutBlockedNotice':
      'Checkout stays blocked until you verify your email address.',
    'profile.securityHeading': 'Account Security & MFA',
    'profile.mfaDescription':
      'Enroll a TOTP authenticator app or passkey to protect your account and sensitive actions.',
    'profile.mfaSetupLink': 'Set up MFA (TOTP / Passkey)',
    'profile.manageSessionsLink': 'Manage Active Sessions',
    'profile.signOutAction': 'Sign Out',
    'profile.retryAction': 'Retry',
    'sessions.title': 'Active Sessions',
    'sessions.subtitle':
      'Review signed-in devices and revoke any unfamiliar session or lost phone immediately.',
    'sessions.loading': 'Loading active sessions...',
    'sessions.loadError': 'Could not load active sessions. Please try again.',
    'sessions.empty': 'No active sessions found.',
    'sessions.currentBadge': 'Current session',
    'sessions.unknownDevice': 'Unknown device',
    'sessions.ipLabel': 'IP Address',
    'sessions.startedLabel': 'Started',
    'sessions.expiresLabel': 'Expires',
    'sessions.statusLabel': 'Status',
    'sessions.statusActive': 'Active',
    'sessions.statusRevoked': 'Revoked',
    'sessions.revokeAction': 'Revoke session',
    'sessions.revokingAction': 'Revoking...',
    'sessions.revokeAllAction': 'Revoke all sessions',
    'sessions.revokingAllAction': 'Revoking all...',
    'sessions.revokedSuccess': 'Session revoked successfully.',
    'sessions.revokedAllSuccess': 'All sessions have been revoked.',
    'sessions.revokeError': 'Could not revoke session. Please try again.',
    'sessions.backToAccount': 'Back to My Account',
    'sessions.retryAction': 'Retry',
  },
};

export function translateAccount(
  locale: SupportedLocale,
  key: AccountTranslationKey,
): string {
  return ACCOUNT_TRANSLATIONS[locale][key];
}
