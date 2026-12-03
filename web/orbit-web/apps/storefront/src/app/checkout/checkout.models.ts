import { InjectionToken } from '@angular/core';
import { AbstractControl, ValidationErrors } from '@angular/forms';

export type PaymentMethodOption = 'Card' | 'Meeza' | 'MobileWallet';

export type CheckoutStep =
  | 'Started'
  | 'Priced'
  | 'StockReserved'
  | 'PaymentInitiated'
  | 'Completed'
  | 'Compensating'
  | 'Rejected'
  | 'Expired';

export interface StartCheckoutAddressInput {
  readonly recipientName: string;
  readonly phone: string;
  readonly line1: string;
  readonly line2: string | null;
  readonly city: string;
  readonly governorateCode: string;
  readonly postalCode: string | null;
  readonly countryCode: string;
}

export interface StartCheckoutRequest {
  readonly paymentMethod: PaymentMethodOption;
  readonly shippingAddress: StartCheckoutAddressInput;
  readonly couponCode: string | null;
}

export interface StartCheckoutResponse {
  readonly orderGroupId: string;
  readonly step: CheckoutStep;
  readonly grandTotalMinorUnits: number;
  readonly currencyCode: string;
  readonly paymentIntentId: string;
  readonly captureMode: string;
  readonly clientToken: string | null;
  readonly redirectUrl: string | null;
  readonly expiresAt: string;
}

export interface CheckoutStatusDto {
  readonly orderGroupId: string;
  readonly buyerId: string;
  readonly step: CheckoutStep;
  readonly grandTotalMinorUnits: number;
  readonly currencyCode: string;
  readonly paymentIntentId: string | null;
  readonly expiresAt: string;
  readonly subOrderIds: readonly string[];
  readonly failureReason: string | null;
}

export interface EgyptGovernorate {
  readonly code: string;
  readonly ar: string;
  readonly en: string;
}

export interface CheckoutPollConfig {
  readonly intervalMs: number;
  readonly maxAttempts: number;
}

export const CHECKOUT_LAST_ORDER_GROUP_KEY =
  'orbit_checkout_last_order_group_id';

export const CHECKOUT_POLL_CONFIG = new InjectionToken<CheckoutPollConfig>(
  'CHECKOUT_POLL_CONFIG',
  {
    providedIn: 'root',
    factory: () => ({
      intervalMs: 2000,
      maxAttempts: 30,
    }),
  },
);

export const EGYPT_GOVERNORATES: readonly EgyptGovernorate[] = [
  { code: 'CAI', ar: 'القاهرة', en: 'Cairo' },
  { code: 'GIZ', ar: 'الجيزة', en: 'Giza' },
  { code: 'ALX', ar: 'الإسكندرية', en: 'Alexandria' },
  { code: 'QAL', ar: 'القليوبية', en: 'Qalyubia' },
  { code: 'DK', ar: 'الدقهلية', en: 'Dakahlia' },
  { code: 'SHR', ar: 'الشرقية', en: 'Sharqia' },
  { code: 'GHB', ar: 'الغربية', en: 'Gharbia' },
  { code: 'MNF', ar: 'المنوفية', en: 'Monufia' },
  { code: 'BHR', ar: 'البحيرة', en: 'Beheira' },
  { code: 'KFS', ar: 'كفر الشيخ', en: 'Kafr El Sheikh' },
  { code: 'DMY', ar: 'دمياط', en: 'Damietta' },
  { code: 'PTS', ar: 'بورسعيد', en: 'Port Said' },
  { code: 'ISM', ar: 'الإسماعيلية', en: 'Ismailia' },
  { code: 'SUZ', ar: 'السويس', en: 'Suez' },
  { code: 'FYM', ar: 'الفيوم', en: 'Faiyum' },
  { code: 'BNS', ar: 'بني سويف', en: 'Beni Suef' },
  { code: 'MNY', ar: 'المنيا', en: 'Minya' },
  { code: 'AST', ar: 'أسيوط', en: 'Asyut' },
  { code: 'SHG', ar: 'سوهاج', en: 'Sohag' },
  { code: 'QNA', ar: 'قنا', en: 'Qena' },
  { code: 'LXR', ar: 'الأقصر', en: 'Luxor' },
  { code: 'ASN', ar: 'أسوان', en: 'Aswan' },
  { code: 'RSS', ar: 'البحر الأحمر', en: 'Red Sea' },
  { code: 'MT', ar: 'مطروح', en: 'Matrouh' },
  { code: 'WAD', ar: 'الوادي الجديد', en: 'New Valley' },
  { code: 'NSI', ar: 'شمال سيناء', en: 'North Sinai' },
  { code: 'SSI', ar: 'جنوب سيناء', en: 'South Sinai' },
];

const EGYPT_MOBILE_PATTERN = /^(?:\+20|0020|0)?(1[0125]\d{8})$/;

export function normalizeEgyptianPhone(raw: string): string {
  const compact = raw.replace(/[\s()-]/g, '').trim();
  const match = EGYPT_MOBILE_PATTERN.exec(compact);
  return match ? `+20${match[1]}` : raw.trim();
}

export function egyptianPhoneValidator(
  control: AbstractControl<string>,
): ValidationErrors | null {
  const value = (control.value ?? '').replace(/[\s()-]/g, '').trim();
  if (!value) {
    return null;
  }

  return EGYPT_MOBILE_PATTERN.test(value) ? null : { egyptianPhone: true };
}

export function isTerminalCheckoutStep(step: CheckoutStep): boolean {
  return step === 'Completed' || step === 'Rejected' || step === 'Expired';
}

export function isSafePaymentRedirectUrl(
  url: string | null | undefined,
): boolean {
  if (!url) {
    return false;
  }

  const trimmed = url.trim();
  if (trimmed.startsWith('/') && !trimmed.startsWith('//')) {
    return true;
  }

  try {
    const parsed = new URL(trimmed);
    return parsed.protocol === 'https:';
  } catch {
    return false;
  }
}

export function createIdempotencyKey(): string {
  if (
    typeof globalThis.crypto !== 'undefined' &&
    typeof globalThis.crypto.randomUUID === 'function'
  ) {
    return globalThis.crypto.randomUUID();
  }

  return `orbit-${Date.now()}-${Math.random().toString(36).slice(2, 12)}`;
}
