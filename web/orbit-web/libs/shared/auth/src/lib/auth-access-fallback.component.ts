import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { LocaleService, SupportedLocale } from '@orbit-web/shared/i18n';
import { sanitizeLocalReturnUrl } from './auth.models';
import { AuthService } from './auth.service';
import { AuthStore } from './auth.store';

type AuthFallbackTranslationKey =
  | 'auth.signInTitle'
  | 'auth.signInSubtitle'
  | 'auth.signInAction'
  | 'auth.unauthorizedTitle'
  | 'auth.unauthorizedSubtitle'
  | 'auth.switchAccountAction'
  | 'auth.backHomeAction';

const AUTH_FALLBACK_TRANSLATIONS: Readonly<
  Record<SupportedLocale, Record<AuthFallbackTranslationKey, string>>
> = {
  'ar-EG': {
    'auth.signInTitle': 'مطلوب تسجيل الدخول',
    'auth.signInSubtitle':
      'يرجى تسجيل الدخول للمتابعة إلى هذه الصفحة في بوابة أوربت.',
    'auth.signInAction': 'تسجيل الدخول',
    'auth.unauthorizedTitle': 'غير مصرح بالوصول',
    'auth.unauthorizedSubtitle':
      'حسابك الحالي لا يملك الصلاحيات المطلوبة للوصول إلى هذه الصفحة.',
    'auth.switchAccountAction': 'تسجيل الدخول بحساب آخر',
    'auth.backHomeAction': 'العودة للرئيسية',
  },
  en: {
    'auth.signInTitle': 'Sign in required',
    'auth.signInSubtitle':
      'Please sign in with an authorized account to continue to this portal section.',
    'auth.signInAction': 'Sign in',
    'auth.unauthorizedTitle': 'Access restricted',
    'auth.unauthorizedSubtitle':
      'Your signed-in account does not have the required role to open this page.',
    'auth.switchAccountAction': 'Sign in with another account',
    'auth.backHomeAction': 'Back to home',
  },
};

@Component({
  selector: 'orbit-portal-auth-fallback',
  standalone: true,
  imports: [RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .orbit-auth-fallback {
      max-inline-size: 32rem;
      margin-inline: auto;
      margin-block: 2rem;
      padding-block: 1.5rem;
      padding-inline: 1.5rem;
      border: 1px solid #cbd5e1;
      border-inline-start: 4px solid #0284c7;
      border-radius: 0.75rem;
      background-color: #ffffff;
      text-align: start;
      display: grid;
      gap: 0.75rem;
    }

    .orbit-auth-fallback__title {
      margin-block: 0;
      font-size: 1.25rem;
      color: #0f172a;
    }

    .orbit-auth-fallback__body {
      margin-block: 0;
      color: #475569;
    }

    .orbit-auth-fallback__actions {
      display: flex;
      flex-wrap: wrap;
      gap: 0.75rem;
    }

    .orbit-auth-fallback__primary {
      padding-block: 0.5rem;
      padding-inline: 1rem;
      border: none;
      border-radius: 0.375rem;
      background-color: #0284c7;
      color: #ffffff;
      font: inherit;
      font-weight: 600;
      cursor: pointer;
    }

    .orbit-auth-fallback__secondary {
      padding-block: 0.5rem;
      padding-inline: 1rem;
      border: 1px solid #cbd5e1;
      border-radius: 0.375rem;
      color: #0f172a;
      text-decoration: none;
      font-weight: 600;
    }
  `,
  template: `
    <section
      class="orbit-auth-fallback"
      [attr.dir]="isRtl() ? 'rtl' : 'ltr'"
      [attr.lang]="locale()"
      data-testid="portal-auth-fallback"
    >
      @if (isUnauthorized()) {
        <h2 class="orbit-auth-fallback__title">
          {{ t('auth.unauthorizedTitle') }}
        </h2>
        <p class="orbit-auth-fallback__body">
          {{ t('auth.unauthorizedSubtitle') }}
        </p>
        <div class="orbit-auth-fallback__actions">
          <button
            type="button"
            class="orbit-auth-fallback__primary"
            data-testid="auth-fallback-signin"
            (click)="signIn()"
          >
            {{ t('auth.switchAccountAction') }}
          </button>
          <a
            class="orbit-auth-fallback__secondary"
            routerLink="/"
            data-testid="auth-fallback-home"
          >
            {{ t('auth.backHomeAction') }}
          </a>
        </div>
      } @else {
        <h2 class="orbit-auth-fallback__title">{{ t('auth.signInTitle') }}</h2>
        <p class="orbit-auth-fallback__body">{{ t('auth.signInSubtitle') }}</p>
        <div class="orbit-auth-fallback__actions">
          <button
            type="button"
            class="orbit-auth-fallback__primary"
            data-testid="auth-fallback-signin"
            (click)="signIn()"
          >
            {{ t('auth.signInAction') }}
          </button>
        </div>
      }
    </section>
  `,
})
export class PortalAuthFallbackComponent {
  private readonly authService = inject(AuthService);
  private readonly authStore = inject(AuthStore);
  private readonly route = inject(ActivatedRoute);
  private readonly localeService = inject(LocaleService);

  readonly locale = this.localeService.locale;
  readonly isRtl = this.localeService.isRtl;
  readonly isUnauthorized = computed(
    () =>
      this.authStore.isAuthenticated() &&
      this.route.snapshot.data['mode'] !== 'login',
  );

  t(key: AuthFallbackTranslationKey): string {
    return AUTH_FALLBACK_TRANSLATIONS[this.locale()][key];
  }

  signIn(): void {
    const returnUrl = sanitizeLocalReturnUrl(
      this.route.snapshot.queryParamMap.get('returnUrl') ?? '/',
    );
    this.authService.login({ returnUrl });
  }
}
